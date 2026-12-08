using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using FreePress.Debugger.Core;
using FreePressIde.Dcl;
using FreePressIde.Features;
using FreePressIde.Lisp;
using FreePressIde.Project;

namespace FreePressIde.Ai
{
    /// <summary>
    /// 命令行入口：把 IDE 的能力暴露给脚本 / CI / AI agent。
    ///
    ///   FreePressIde.exe --cli check D:\FreePressProjects\BuildVLX\FreePress.prj
    ///   FreePressIde.exe --cli dcl-png D:\x.dcl --out D:\x.png --scale 2
    ///   FreePressIde.exe --cli call ide_lisp_check --json "{\"path\":\"a.lsp\"}"
    ///
    /// 之所以单独做一层而不是让脚本去解析 MCP 协议：命令行能直接跑在 CI 里，
    /// 也能被 agent 用最朴素的方式调用（拿到 stdout 就行）。
    /// </summary>
    public static class CliRunner
    {
        private static StreamWriter _out;

        public static int Run(string[] args)
        {
            // 编码这块 Windows 上很容易翻车。实测结论：.NET 里 Encoding.Default 就是 UTF-8，
            // 所以不管是否重定向，写出去的字节一直都是 UTF-8（用 xxd 核对过）。真正的差别是
            // 显示这一侧：cmd/PowerShell 窗口默认代码页 936(GBK)，按 GBK 解 UTF-8 字节就是乱码。
            // 所以统一用 UTF-8 写，只在直接开控制台时顺手把代码页切到 65001。
            Encoding encoding = new UTF8Encoding(false);
            if (!Console.IsOutputRedirected)
            {
                try
                {
                    Console.OutputEncoding = encoding;
                }
                catch
                {
                    // 控制台被宿主接管时可能不允许改代码页，忽略即可（字节仍是 UTF-8）
                }
            }
            _out = new StreamWriter(Console.OpenStandardOutput(), encoding) { AutoFlush = true };
            if (args == null || args.Length == 0)
            {
                PrintHelp();
                return 2;
            }

            string command = args[0].ToLowerInvariant();
            List<string> positional = new List<string>();
            Dictionary<string, string> options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<string> flags = new List<string>();
            for (int i = 1; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg.StartsWith("--", StringComparison.Ordinal))
                {
                    string name = arg.Substring(2);
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        options[name] = args[i + 1];
                        i++;
                    }
                    else
                    {
                        flags.Add(name);
                    }
                }
                else
                {
                    positional.Add(arg);
                }
            }

            try
            {
                switch (command)
                {
                    case "help":
                    case "--help":
                    case "-h":
                        PrintHelp();
                        return 0;
                    case "check":
                        return Check(positional, options, flags);
                    case "format":
                        return Format(positional, options, flags);
                    case "outline":
                        return Outline(positional, options, flags);
                    case "eval":
                        return Eval(positional, options);
                    case "dcl-parse":
                        return DclParse(positional, options, flags);
                    case "dcl-extract":
                        return DclExtract(positional, options, flags);
                    case "dcl-format":
                        return DclFormat(positional, options, flags);
                    case "dcl-png":
                        return DclPng(positional, options);
                    case "tools":
                        return Tools(flags);
                    case "call":
                        return Call(positional, options);
                    case "skill-list":
                        return SkillList(positional, options, flags);
                    case "skill-show":
                        return SkillShow(positional, options);
                    case "skill-new":
                        return SkillNew(positional, options, flags);
                    case "skill-apply":
                        return SkillApply(positional, options, flags);
                    case "git-status":
                        return GitStatus(positional, options, flags);
                    case "git-diff":
                        return GitDiff(positional, options, flags);
                    case "git-log":
                        return GitLog(positional, options, flags);
                    case "git-stage":
                        return GitStage(positional, options, flags);
                    case "git-commit":
                        return GitCommit(positional, options, flags);
                    case "git-branch":
                        return GitBranch(positional, options, flags);
                    case "mcp":
                        return McpServer.Run(GetOption(options, "cwd"));
                    case "lsp":
                        return LspServer.Run(GetOption(options, "cwd"));
                    default:
                        WriteLine("未知命令: " + command);
                        PrintHelp();
                        return 2;
                }
            }
            catch (Exception ex)
            {
                WriteLine("执行失败: " + ex.Message);
                return 1;
            }
        }

        // ------------------------------------------------------------------
        // 子命令
        // ------------------------------------------------------------------

        private static int Check(List<string> positional, Dictionary<string, string> options, List<string> flags)
        {
            if (positional.Count == 0)
            {
                WriteLine("用法: --cli check <工程|目录|文件> [--json]");
                return 2;
            }
            string target = IdeToolRegistry.ResolvePath(positional[0]);
            string error;
            IdeProjectInfo info = IdeProjectInfo.Detect(target, out error);
            // Detect 只认工程/目录；但帮助里写的是 <工程|目录|文件>，所以单文件要能直接检查
            // （CI 里最常用的就是"只检查我刚改的那一个 .lsp"）。
            if ((info == null || info.LispFiles.Count == 0) && File.Exists(target)
                && IdeProjectInfo.IsLispSource(target))
            {
                info = new IdeProjectInfo
                {
                    Path = target,
                    Name = System.IO.Path.GetFileNameWithoutExtension(target),
                    Kind = ProjectKind.Lisp,
                    RootDirectory = System.IO.Path.GetDirectoryName(target)
                };
                info.LispFiles.Add(target);
                error = null;
            }
            if (info == null || info.LispFiles.Count == 0)
            {
                WriteLine("没有可检查的 LISP 文件: " + (error ?? target));
                return 2;
            }
            LispBuildService.BuildSummary summary = LispBuildService.CheckProject(info.LispFiles, null, line =>
            {
                if (!flags.Contains("json"))
                {
                    WriteLine(line);
                }
            });
            if (flags.Contains("json"))
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("{");
                sb.AppendLine("  \"project\": " + JsonStr(info.Path) + ",");
                sb.AppendLine("  \"files\": " + info.LispFiles.Count + ",");
                sb.AppendLine("  \"errors\": " + summary.ErrorCount + ",");
                sb.AppendLine("  \"warnings\": " + summary.WarningCount);
                sb.AppendLine("}");
                WriteLine(sb.ToString());
            }
            else
            {
                WriteLine(summary.ToText());
            }
            return summary.ErrorCount == 0 ? 0 : 1;
        }

        private static int Format(List<string> positional, Dictionary<string, string> options, List<string> flags)
        {
            if (positional.Count == 0)
            {
                WriteLine("用法: --cli format <文件|-> [--wide] [--write]");
                return 2;
            }
            string text = ReadInput(positional[0]);
            if (text == null)
            {
                return 2;
            }
            string error;
            string formatted = LispEditorServices.FormatStyled(text, flags.Contains("wide"), out error);
            if (!string.IsNullOrEmpty(error))
            {
                WriteLine("格式化失败: " + error);
                return 1;
            }
            if (flags.Contains("write") && positional[0] != "-")
            {
                File.WriteAllText(IdeToolRegistry.ResolvePath(positional[0]), formatted, new UTF8Encoding(false));
                WriteLine("已写回 " + positional[0]);
                return 0;
            }
            Write(formatted);
            return 0;
        }

        private static int Outline(List<string> positional, Dictionary<string, string> options, List<string> flags)
        {
            if (positional.Count == 0)
            {
                WriteLine("用法: --cli outline <文件|-> [--json]");
                return 2;
            }
            string text = ReadInput(positional[0]);
            if (text == null)
            {
                return 2;
            }
            List<LispOutlineItem> items = LispEditorServices.Outline(text);
            if (flags.Contains("json"))
            {
                WriteLine(JsonSerializer.Serialize(items.Select(i => new
                {
                    name = i.Name,
                    line = i.Line,
                    isCommand = i.IsCommand
                }), IdeTools.JsonOut));
                return 0;
            }
            foreach (LispOutlineItem item in items)
            {
                WriteLine((item.IsCommand ? "命令  " : "函数  ") + item.Name.PadRight(32) + " 行 " + item.Line);
            }
            WriteLine("共 " + items.Count + " 个定义。");
            return 0;
        }

        private static int Eval(List<string> positional, Dictionary<string, string> options)
        {
            string code = positional.Count > 0 ? positional[0] : GetOption(options, "code");
            if (string.IsNullOrEmpty(code))
            {
                WriteLine("用法: --cli eval \"(+ 1 2)\" [--file x.lsp]");
                return 2;
            }
            LispInterpreter interpreter = LispInterpreter.Current;
            interpreter.KeepEnvironment = false;
            string result = interpreter.ExecuteText(code, GetOption(options, "file") ?? "<cli>");
            WriteLine(result ?? "nil");
            return result != null && result.StartsWith("错误", StringComparison.Ordinal) ? 1 : 0;
        }

        private static int DclParse(List<string> positional, Dictionary<string, string> options, List<string> flags)
        {
            string text = positional.Count > 0 ? ReadInput(positional[0]) : GetOption(options, "text");
            if (text == null)
            {
                WriteLine("用法: --cli dcl-parse <文件|-> [--json]");
                return 2;
            }
            DclDocument document;
            string error;
            if (!DclParser.TryParse(text, out document, out error))
            {
                WriteLine("DCL 解析失败: " + error);
                return 1;
            }
            if (flags.Contains("json"))
            {
                WriteLine(JsonSerializer.Serialize(new
                {
                    dialogs = document.Dialogs.Select(d => new
                    {
                        name = d.Name,
                        label = d.Label,
                        keys = document.KeysOf(d)
                    })
                }, IdeTools.JsonOut));
                return 0;
            }
            Write(document.Describe());
            return 0;
        }

        private static int DclExtract(List<string> positional, Dictionary<string, string> options, List<string> flags)
        {
            if (positional.Count == 0)
            {
                WriteLine("用法: --cli dcl-extract <lsp 文件> [--json]");
                return 2;
            }
            List<EmbeddedDcl> items = DclExtractor.FromFile(IdeToolRegistry.ResolvePath(positional[0]));
            if (items.Count == 0)
            {
                WriteLine("没有找到内嵌 DCL。");
                return 1;
            }
            if (flags.Contains("json"))
            {
                WriteLine(JsonSerializer.Serialize(items.Select(i => new
                {
                    name = i.Name,
                    startLine = i.StartLine,
                    endLine = i.EndLine,
                    staticLines = i.StaticLines,
                    dynamicLines = i.DynamicLines,
                    dynamicSamples = i.DynamicSamples,
                    source = i.Source
                }), IdeTools.JsonOut));
                return 0;
            }
            foreach (EmbeddedDcl item in items)
            {
                WriteLine("==== " + item.Title + " ====");
                for (int i = 0; i < item.DynamicSamples.Count; i++)
                {
                    WriteLine("  动态行跳过: " + item.DynamicSamples[i]);
                }
                Write(item.Source);
                WriteLine(string.Empty);
            }
            return 0;
        }

        private static int DclFormat(List<string> positional, Dictionary<string, string> options, List<string> flags)
        {
            if (positional.Count == 0)
            {
                WriteLine("用法: --cli dcl-format <文件|-> [--write]");
                return 2;
            }
            string text = ReadInput(positional[0]);
            if (text == null)
            {
                return 2;
            }
            DclDocument document;
            string error;
            if (!DclParser.TryParse(text, out document, out error))
            {
                WriteLine("DCL 解析失败: " + error);
                return 1;
            }
            string formatted = document.ToSource();
            if (flags.Contains("write") && positional[0] != "-")
            {
                File.WriteAllText(IdeToolRegistry.ResolvePath(positional[0]), formatted, new UTF8Encoding(false));
                WriteLine("已写回 " + positional[0]);
                return 0;
            }
            Write(formatted);
            return 0;
        }

        private static int DclPng(List<string> positional, Dictionary<string, string> options)
        {
            if (positional.Count == 0)
            {
                WriteLine("用法: --cli dcl-png <文件|-> --out x.png [--scale 2]");
                return 2;
            }
            string text = ReadInput(positional[0]);
            if (text == null)
            {
                return 2;
            }
            DclDocument document;
            string error;
            if (!DclParser.TryParse(text, out document, out error))
            {
                WriteLine("DCL 解析失败: " + error);
                return 1;
            }
            double scale = 1.0;
            string scaleText = GetOption(options, "scale");
            if (scaleText != null)
            {
                double.TryParse(scaleText, NumberStyles.Float, CultureInfo.InvariantCulture, out scale);
            }
            if (scale <= 0)
            {
                scale = 1.0;
            }
            string outPath = IdeToolRegistry.ResolvePath(GetOption(options, "out")
                ?? System.IO.Path.ChangeExtension(IdeToolRegistry.ResolvePath(positional[0]), ".png"));
            DclTile dialog = document.FindDialog(GetOption(options, "dialog"));
            DclRenderer.ExportPng(dialog, outPath, scale, false);
            FileInfo info = new FileInfo(outPath);
            WriteLine("PNG: " + outPath + "（" + info.Length + " 字节）");
            return 0;
        }

        private static int Tools(List<string> flags)
        {
            if (flags.Contains("json"))
            {
                WriteLine("{\"tools\":" + IdeToolRegistry.BuildToolsJson(false) + "}");
                return 0;
            }
            foreach (IdeTool tool in IdeToolRegistry.All)
            {
                WriteLine(tool.Name.PadRight(22) + tool.Title);
            }
            WriteLine("共 " + IdeToolRegistry.All.Count + " 个工具。用 --cli tools --json 取完整 schema。");
            return 0;
        }

        private static int Call(List<string> positional, Dictionary<string, string> options)
        {
            if (positional.Count == 0)
            {
                WriteLine("用法: --cli call <工具名> [--json \"{...}\"]");
                return 2;
            }
            string json = GetOption(options, "json") ?? "{}";
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(json);
            }
            catch (Exception ex)
            {
                WriteLine("参数 JSON 无效: " + ex.Message);
                return 2;
            }
            using (document)
            {
                IdeToolResult result = IdeToolRegistry.Invoke(positional[0], document.RootElement);
                Write(result.Text);
                return result.IsError ? 1 : 0;
            }
        }

        // ------------------------------------------------------------------
        // 辅助
        // ------------------------------------------------------------------

        private static string ReadInput(string pathOrDash)
        {
            if (pathOrDash == "-")
            {
                return Console.In.ReadToEnd();
            }
            string path = IdeToolRegistry.ResolvePath(pathOrDash);
            if (!File.Exists(path))
            {
                WriteLine("文件不存在: " + path);
                return null;
            }
            return IdeTools.ReadText(path);
        }

        // ------------------------------------------------------------------
        // 技能子命令
        // ------------------------------------------------------------------

        private static int SkillList(List<string> positional, Dictionary<string, string> options, List<string> flags)
        {
            string query = positional.Count > 0 ? positional[0] : GetOption(options, "query");
            IList<Skill> skills = SkillLibrary.Search(query);
            if (flags.Contains("json"))
            {
                Write(JsonSerializer.Serialize(skills.Select(s => new
                {
                    name = s.Name,
                    description = s.Description,
                    tools = s.Tools,
                    scope = s.Scope,
                    path = s.Path ?? string.Empty
                }).ToList(), IdeTools.JsonOut));
                return 0;
            }
            foreach (Skill skill in skills)
            {
                WriteLine(skill.Name.PadRight(28) + "[" + skill.Scope + "]  " + (skill.Description ?? string.Empty));
            }
            WriteLine("共 " + skills.Count + " 个技能；工程级=" + (SkillLibrary.ProjectRoot ?? "(无)")
                + " · 用户级=" + SkillLibrary.UserRoot);
            return 0;
        }

        private static int SkillShow(List<string> positional, Dictionary<string, string> options)
        {
            Skill skill = SkillLibrary.Find(positional.Count > 0 ? positional[0] : GetOption(options, "name"));
            if (skill == null)
            {
                WriteLine("没有这个技能。可用：" + string.Join(", ", SkillLibrary.All().Select(s => s.Name)));
                return 2;
            }
            WriteLine("name: " + skill.Name);
            WriteLine("scope: " + skill.Scope + (skill.IsBuiltIn ? string.Empty : "  " + skill.Path));
            WriteLine("tools: " + (skill.Tools ?? string.Empty));
            WriteLine(new string('-', 60));
            Write(skill.Body);
            return 0;
        }

        private static int SkillApply(List<string> positional, Dictionary<string, string> options, List<string> flags)
        {
            Skill skill = SkillLibrary.Find(positional.Count > 0 ? positional[0] : GetOption(options, "name"));
            if (skill == null)
            {
                WriteLine("没有这个技能");
                return 2;
            }
            string file = GetOption(options, "file");
            if (!string.IsNullOrEmpty(file))
            {
                file = IdeToolRegistry.ResolvePath(file);
            }
            Write(SkillLibrary.Render(skill, GetOption(options, "args"), file,
                GetOption(options, "selection"), IdeToolRegistry.WorkspaceRoot));
            return 0;
        }

        private static int SkillNew(List<string> positional, Dictionary<string, string> options, List<string> flags)
        {
            string name = positional.Count > 0 ? positional[0] : GetOption(options, "name");
            string body = GetOption(options, "body");
            string bodyFile = GetOption(options, "body-file");
            if (!string.IsNullOrEmpty(bodyFile) && File.Exists(IdeToolRegistry.ResolvePath(bodyFile)))
            {
                body = File.ReadAllText(IdeToolRegistry.ResolvePath(bodyFile));
            }
            string message = SkillLibrary.Create(name, GetOption(options, "description"), body,
                GetOption(options, "tools"), GetOption(options, "scope") ?? "工程", flags.Contains("overwrite"));
            WriteLine(message);
            return message.StartsWith("已创建", StringComparison.Ordinal) ? 0 : 2;
        }

        // ------------------------------------------------------------------
        // Git 子命令（脚本/CI 里查状态、按 diff 生成提交信息）
        // ------------------------------------------------------------------

        private static string GitRepo(Dictionary<string, string> options, out int exitCode)
        {
            exitCode = 0;
            if (!GitService.Available)
            {
                WriteLine("未找到 git.exe（安装 Git for Windows 或加入 PATH）。");
                exitCode = 2;
                return null;
            }
            string path = IdeToolRegistry.ResolvePath(GetOption(options, "path") ?? IdeToolRegistry.WorkspaceRoot);
            string root = GitService.FindRepository(path);
            if (root == null)
            {
                WriteLine("不是 git 仓库: " + path);
                exitCode = 2;
            }
            return root;
        }

        private static int GitStatus(List<string> positional, Dictionary<string, string> options, List<string> flags)
        {
            int exit;
            string root = GitRepo(options, out exit);
            if (root == null)
            {
                return exit;
            }
            List<GitFileChange> changes = GitService.Status(root);
            int ahead, behind;
            GitService.Branches(root, out ahead, out behind);
            if (flags.Contains("json"))
            {
                Write(JsonSerializer.Serialize(new
                {
                    repo = root,
                    branch = GitService.CurrentBranch(root),
                    ahead = ahead,
                    behind = behind,
                    changes = changes.Select(c => new
                    {
                        path = c.Path,
                        original = c.OriginalPath,
                        code = c.CodeText,
                        kind = c.KindText,
                        staged = c.IsStaged
                    }).ToList()
                }, IdeTools.JsonOut));
                return 0;
            }
            WriteLine("仓库: " + root);
            WriteLine("分支: " + GitService.CurrentBranch(root) + "（领先 " + ahead + " / 落后 " + behind + "）");
            foreach (GitFileChange change in changes)
            {
                WriteLine("  [" + change.CodeText + "] " + change.KindText + "  " + change.DisplayPath);
            }
            WriteLine("共 " + changes.Count + " 个变更。");
            return 0;
        }

        private static int GitDiff(List<string> positional, Dictionary<string, string> options, List<string> flags)
        {
            int exit;
            string root = GitRepo(options, out exit);
            if (root == null)
            {
                return exit;
            }
            string file = positional.Count > 0 ? positional[0] : GetOption(options, "file");
            if (string.IsNullOrEmpty(file))
            {
                WriteLine("用法: --cli git-diff <文件> [--staged]");
                return 2;
            }
            Write(GitService.Diff(root, IdeTools.RelPath(root, file), flags.Contains("staged")));
            return 0;
        }

        private static int GitLog(List<string> positional, Dictionary<string, string> options, List<string> flags)
        {
            int exit;
            string root = GitRepo(options, out exit);
            if (root == null)
            {
                return exit;
            }
            int count = 20;
            string countText = GetOption(options, "count");
            if (!string.IsNullOrEmpty(countText))
            {
                int.TryParse(countText, out count);
            }
            string file = positional.Count > 0 ? positional[0] : GetOption(options, "file");
            foreach (GitService.CommitInfo commit in GitService.Log(root, count,
                string.IsNullOrEmpty(file) ? null : IdeTools.RelPath(root, file)))
            {
                WriteLine(commit.Hash.PadRight(10) + commit.Date.PadRight(12) + commit.Author.PadRight(16) + commit.Subject);
            }
            return 0;
        }

        private static int GitStage(List<string> positional, Dictionary<string, string> options, List<string> flags)
        {
            int exit;
            string root = GitRepo(options, out exit);
            if (root == null)
            {
                return exit;
            }
            bool unstage = flags.Contains("unstage");
            List<string> files = positional.Select(f => IdeTools.RelPath(root, f)).ToList();
            GitResult result = unstage
                ? GitService.Unstage(root, files, positional.Count == 0)
                : GitService.Stage(root, files, positional.Count == 0);
            WriteLine(result.Ok ? (unstage ? "已取消暂存。" : "已暂存。") : result.Combined);
            return result.Ok ? 0 : 1;
        }

        private static int GitCommit(List<string> positional, Dictionary<string, string> options, List<string> flags)
        {
            int exit;
            string root = GitRepo(options, out exit);
            if (root == null)
            {
                return exit;
            }
            string message = GetOption(options, "message");
            if (string.IsNullOrEmpty(message))
            {
                message = positional.Count > 0 ? string.Join(" ", positional) : null;
            }
            if (string.IsNullOrEmpty(message))
            {
                WriteLine("用法: --cli git-commit -m \"提交信息\" [--all]");
                return 2;
            }
            GitResult result = GitService.Commit(root, message, flags.Contains("all"));
            WriteLine(result.Ok ? result.Combined : result.Combined);
            return result.Ok ? 0 : 1;
        }

        private static int GitBranch(List<string> positional, Dictionary<string, string> options, List<string> flags)
        {
            int exit;
            string root = GitRepo(options, out exit);
            if (root == null)
            {
                return exit;
            }
            int ahead, behind;
            List<GitService.BranchInfo> branches = GitService.Branches(root, out ahead, out behind);
            WriteLine("当前: " + GitService.CurrentBranch(root) + "（领先 " + ahead + " / 落后 " + behind + "）");
            foreach (GitService.BranchInfo branch in branches)
            {
                WriteLine((branch.IsCurrent ? "* " : "  ") + branch.Name
                    + (string.IsNullOrEmpty(branch.Upstream) ? string.Empty : "  → " + branch.Upstream));
            }
            return 0;
        }

        private static string GetOption(Dictionary<string, string> options, string name)
        {
            string value;
            return options.TryGetValue(name, out value) ? value : null;
        }

        private static string JsonStr(string text)
        {
            return JsonSerializer.Serialize(text ?? string.Empty);
        }

        private static void Write(string text)
        {
            _out.Write(text ?? string.Empty);
            if (!string.IsNullOrEmpty(text) && !text.EndsWith("\n", StringComparison.Ordinal))
            {
                _out.Write('\n');
            }
            _out.Flush();
        }

        private static void WriteLine(string text)
        {
            _out.WriteLine(text ?? string.Empty);
            _out.Flush();
        }

        private static void PrintHelp()
        {
            Write(IdeTools.HelpText());
        }
    }
}
