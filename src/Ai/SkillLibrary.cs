using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FreePressIde.Ai
{
    /// <summary>一个技能：可复用的"提示词 + 允许的工具 + 步骤"包。</summary>
    public sealed class Skill
    {
        public string Name = string.Empty;
        public string Description = string.Empty;
        /// <summary>建议允许调用的工具（空格/逗号分隔），空表示不限制。</summary>
        public string Tools = string.Empty;
        /// <summary>正文（提示词主体，支持 {file} {selection} {project} {args} 占位符）。</summary>
        public string Body = string.Empty;
        /// <summary>所属根目录（内置技能为空）。</summary>
        public string Root = string.Empty;
        /// <summary>工程级 / 用户级 / 内置。</summary>
        public string Scope = "工程";
        public string Path = string.Empty;
        /// <summary>技能目录里的附加文件（脚本、模板等）。</summary>
        public List<string> Files = new List<string>();

        public bool IsBuiltIn
        {
            get { return string.Equals(Scope, "内置", StringComparison.Ordinal); }
        }
    }

    /// <summary>
    /// 技能库：把"怎么做一件事"从对话里沉淀出来，让 IDE 内的 AI 面板、
    /// 外部的 MCP 客户端、HTTP API、CLI 都能复用同一份技能。
    ///
    /// 目录约定沿用通用 skill 格式（WorkBuddy / Claude / Cursor 都是这套）：
    ///   &lt;root&gt;/&lt;技能名&gt;/SKILL.md
    ///   ---
    ///   name: xxx
    ///   description: 一句话说明何时该用
    ///   tools: ide_lisp_check, ide_read_file
    ///   ---
    ///   正文（提示词）
    ///
    /// 三个根目录按优先级：工程级 &lt;WorkspaceRoot&gt;\skills → 用户级 %USERPROFILE%\.freepress\skills → 内置。
    /// 同名时前面的覆盖后面的，所以工程里能覆盖用户级、用户级能覆盖内置。
    /// </summary>
    public static class SkillLibrary
    {
        public const string FileName = "SKILL.md";

        public static string ProjectRoot
        {
            get
            {
                string root = IdeToolRegistry.WorkspaceRoot;
                return string.IsNullOrEmpty(root) ? null : Path.Combine(root, "skills");
            }
        }

        public static string UserRoot
        {
            get { return Path.Combine(AiSettings.ConfigDirectory, "skills"); }
        }

        /// <summary>所有技能（已按优先级合并去重，工程级在前）。</summary>
        public static IList<Skill> All()
        {
            List<Skill> list = new List<Skill>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string root in new[] { ProjectRoot, UserRoot })
            {
                foreach (Skill skill in Scan(root))
                {
                    if (seen.Add(skill.Name))
                    {
                        list.Add(skill);
                    }
                }
            }
            foreach (Skill skill in BuiltIns())
            {
                if (seen.Add(skill.Name))
                {
                    list.Add(skill);
                }
            }
            list.Sort((a, b) =>
            {
                int byScope = ScopeRank(a.Scope).CompareTo(ScopeRank(b.Scope));
                return byScope != 0 ? byScope : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        private static int ScopeRank(string scope)
        {
            if (string.Equals(scope, "工程", StringComparison.Ordinal)) return 0;
            if (string.Equals(scope, "用户", StringComparison.Ordinal)) return 1;
            return 2;
        }

        public static Skill Find(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }
            foreach (Skill skill in All())
            {
                if (string.Equals(skill.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return skill;
                }
            }
            return null;
        }

        public static IList<Skill> Search(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return All();
            }
            string q = query.Trim();
            return All().Where(s =>
                (s.Name ?? string.Empty).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                || (s.Description ?? string.Empty).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                || (s.Body ?? string.Empty).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        // ------------------------------------------------------------------
        // 扫描与解析
        // ------------------------------------------------------------------

        private static IEnumerable<Skill> Scan(string root)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                yield break;
            }
            string[] dirs;
            try
            {
                dirs = Directory.GetDirectories(root);
            }
            catch
            {
                yield break;
            }
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            foreach (string dir in dirs)
            {
                Skill skill = Load(dir, root);
                if (skill != null)
                {
                    yield return skill;
                }
            }
            // 也支持 root 下直接放单个 .md（扁平写法）
            string[] files;
            try
            {
                files = Directory.GetFiles(root, "*.md");
            }
            catch
            {
                yield break;
            }
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (string file in files)
            {
                if (string.Equals(Path.GetFileName(file), FileName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                Skill skill = LoadFile(file, root, Path.GetFileNameWithoutExtension(file));
                if (skill != null)
                {
                    yield return skill;
                }
            }
        }

        /// <summary>读一个技能目录：优先 SKILL.md，其次目录同名 .md，再次任意单个 .md。</summary>
        private static Skill Load(string dir, string root)
        {
            string fallback = Path.Combine(dir, Path.GetFileName(dir) + ".md");
            string path = Path.Combine(dir, FileName);
            if (!File.Exists(path))
            {
                path = File.Exists(fallback) ? fallback : null;
                if (path == null)
                {
                    string[] any = Directory.GetFiles(dir, "*.md");
                    path = any.Length > 0 ? any[0] : null;
                }
            }
            if (path == null)
            {
                return null;
            }
            Skill skill = LoadFile(path, root, Path.GetFileName(dir));
            if (skill != null)
            {
                try
                {
                    foreach (string extra in Directory.GetFiles(dir))
                    {
                        if (!string.Equals(extra, path, StringComparison.OrdinalIgnoreCase))
                        {
                            skill.Files.Add(extra);
                        }
                    }
                }
                catch
                {
                    // 目录读不了就只给主体
                }
            }
            return skill;
        }

        private static Skill LoadFile(string path, string root, string fallbackName)
        {
            try
            {
                string text = File.ReadAllText(path);
                Skill skill = Parse(text, fallbackName);
                skill.Path = path;
                skill.Root = root;
                skill.Scope = IsUnder(path, ProjectRoot) ? "工程" : "用户";
                return skill;
            }
            catch
            {
                return null;
            }
        }

        private static bool IsUnder(string path, string root)
        {
            if (string.IsNullOrEmpty(root))
            {
                return false;
            }
            string a = Path.GetFullPath(path).ToLowerInvariant();
            string b = Path.GetFullPath(root).TrimEnd('\\').ToLowerInvariant() + "\\";
            return a.StartsWith(b, StringComparison.Ordinal);
        }

        /// <summary>解析 front-matter（只认 key: value 的简单形式，不引入 YAML 依赖）。</summary>
        public static Skill Parse(string text, string fallbackName)
        {
            Skill skill = new Skill { Name = fallbackName ?? "skill" };
            string body = text ?? string.Empty;
            if (body.StartsWith("---", StringComparison.Ordinal))
            {
                int end = body.IndexOf("\n---", 1, StringComparison.Ordinal);
                if (end > 0)
                {
                    string head = body.Substring(3, end - 3);
                    body = body.Substring(end + 4).TrimStart('\r', '\n');
                    foreach (string raw in head.Split('\n'))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                        {
                            continue;
                        }
                        int colon = line.IndexOf(':');
                        if (colon <= 0)
                        {
                            continue;
                        }
                        string key = line.Substring(0, colon).Trim().ToLowerInvariant();
                        string value = line.Substring(colon + 1).Trim().Trim('"', '\'');
                        switch (key)
                        {
                            case "name":
                                if (value.Length > 0) skill.Name = value;
                                break;
                            case "description":
                                skill.Description = value;
                                break;
                            case "tools":
                            case "allowed-tools":
                            case "allowed_tools":
                                skill.Tools = value;
                                break;
                        }
                    }
                }
            }
            skill.Body = body.Trim();
            if (string.IsNullOrEmpty(skill.Description))
            {
                // 没写 description 就取正文第一行非空文本，列表里不至于空着
                foreach (string line in skill.Body.Split('\n'))
                {
                    string t = line.Trim().TrimStart('#', ' ');
                    if (t.Length > 0)
                    {
                        skill.Description = t.Length > 90 ? t.Substring(0, 90) + "…" : t;
                        break;
                    }
                }
            }
            return skill;
        }

        // ------------------------------------------------------------------
        // 渲染
        // ------------------------------------------------------------------

        /// <summary>
        /// 把技能渲染成可直接发给模型的提示词。
        /// 占位符：{file} {selection} {project} {args} {kind}
        /// </summary>
        public static string Render(Skill skill, string args, string file, string selection, string project)
        {
            if (skill == null)
            {
                return string.Empty;
            }
            string text = skill.Body ?? string.Empty;
            string kind = string.Empty;
            if (!string.IsNullOrEmpty(file))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                kind = ext == ".lsp" || ext == ".lisp" || ext == ".mnl" ? "AutoLISP"
                    : ext == ".dcl" ? "DCL"
                    : ext == ".cs" ? "C#"
                    : ext == ".xaml" ? "XAML"
                    : ext.TrimStart('.');
            }
            text = text.Replace("{file}", file ?? string.Empty)
                       .Replace("{selection}", selection ?? string.Empty)
                       .Replace("{project}", project ?? IdeToolRegistry.WorkspaceRoot ?? string.Empty)
                       .Replace("{args}", args ?? string.Empty)
                       .Replace("{kind}", kind);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("【技能】" + skill.Name + " — " + skill.Description);
            if (!string.IsNullOrEmpty(skill.Tools))
            {
                sb.AppendLine("【建议工具】" + skill.Tools);
            }
            if (!string.IsNullOrEmpty(file))
            {
                sb.AppendLine("【当前文件】" + file + (string.IsNullOrEmpty(kind) ? string.Empty : " (" + kind + ")"));
            }
            sb.AppendLine();
            sb.Append(text);
            if (!string.IsNullOrEmpty(args))
            {
                sb.AppendLine();
                sb.AppendLine();
                sb.AppendLine("【本次要求】" + args);
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------
        // 创建 / 删除
        // ------------------------------------------------------------------

        /// <summary>把技能写到磁盘。scope=工程/用户；overwrite=false 时已存在则报错。</summary>
        public static string Create(string name, string description, string body, string tools, string scope, bool overwrite)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "技能名不能为空。";
            }
            if (!Regex.IsMatch(name, @"^[A-Za-z0-9][A-Za-z0-9_\-\.]{0,63}$"))
            {
                return "技能名只能用字母、数字、-、_、.，且以字母或数字开头（当前: " + name + "）。";
            }
            string root = string.Equals(scope, "用户", StringComparison.OrdinalIgnoreCase) ? UserRoot : ProjectRoot;
            if (string.IsNullOrEmpty(root))
            {
                return "工作区未设置，无法创建工程级技能（可改用 scope=用户）。";
            }
            string dir = Path.Combine(root, name);
            string file = Path.Combine(dir, FileName);
            if (File.Exists(file) && !overwrite)
            {
                return "技能已存在: " + file + "（要覆盖请传 overwrite=true）。";
            }
            try
            {
                Directory.CreateDirectory(dir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("---");
                sb.AppendLine("name: " + name);
                if (!string.IsNullOrEmpty(description))
                {
                    sb.AppendLine("description: " + description.Replace("\r", " ").Replace("\n", " "));
                }
                if (!string.IsNullOrEmpty(tools))
                {
                    sb.AppendLine("tools: " + tools.Replace("\r", " ").Replace("\n", " "));
                }
                sb.AppendLine("---");
                sb.AppendLine();
                sb.AppendLine(string.IsNullOrWhiteSpace(body) ? "# " + name : body.Trim());
                File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
                return "已创建技能 " + name + " → " + file;
            }
            catch (Exception ex)
            {
                return "创建技能失败: " + ex.Message;
            }
        }

        /// <summary>删除技能（内置技能不可删）。</summary>
        public static string Delete(string name)
        {
            Skill skill = Find(name);
            if (skill == null)
            {
                return "没有这个技能: " + name;
            }
            if (skill.IsBuiltIn)
            {
                return "内置技能不能删除（可用 ide_skill_new 复制一份再改）。";
            }
            try
            {
                string dir = Path.GetDirectoryName(skill.Path);
                if (Directory.Exists(dir) && File.Exists(Path.Combine(dir, FileName)))
                {
                    Directory.Delete(dir, true);
                }
                else if (File.Exists(skill.Path))
                {
                    File.Delete(skill.Path);
                }
                return "已删除技能 " + name;
            }
            catch (Exception ex)
            {
                return "删除技能失败: " + ex.Message;
            }
        }

        public static string ToJson(Skill skill, bool withBody)
        {
            return JsonSerializer.Serialize(new
            {
                name = skill.Name,
                description = skill.Description,
                tools = skill.Tools,
                scope = skill.Scope,
                path = skill.Path ?? string.Empty,
                files = skill.Files ?? new List<string>(),
                body = withBody ? skill.Body : null
            });
        }

        // ------------------------------------------------------------------
        // 内置技能（开箱即用，不依赖磁盘）
        // ------------------------------------------------------------------

        public static IList<Skill> BuiltIns()
        {
            List<Skill> list = new List<Skill>
            {
                Parse(BuiltIn.AutoLispErrorGuard, "autolisp-error-guard"),
                Parse(BuiltIn.AutoLispDclDialog, "autolisp-dcl-dialog"),
                Parse(BuiltIn.AutoLispReview, "autolisp-review"),
                Parse(BuiltIn.CSharpCommand, "csharp-autocad-command"),
                Parse(BuiltIn.GitCommit, "git-commit-message")
            };
            foreach (Skill skill in list)
            {
                skill.Scope = "内置";
                skill.Root = string.Empty;
            }
            return list;
        }

        private static class BuiltIn
        {
            public const string AutoLispErrorGuard =
@"---
name: autolisp-error-guard
description: 给 AutoLISP 命令补 *error* 保护与现场恢复（图层/对象捕捉/命令回显），避免中途出错把用户环境搞乱
tools: ide_read_file, ide_lisp_check, ide_lisp_format
---
目标：把 {file} 里的命令改成""出错也能还原现场""的写法。

步骤：
1. 用 ide_read_file 读文件，找出所有 (defun c:xxx ...) 命令。
2. 为每个命令加保护，模板：

   (defun c:{args} ( / *error* old-osmode old-cmdecho )
     (setq old-osmode (getvar ""OSMODE"")
           old-cmdecho (getvar ""CMDECHO"")
           *error* (lambda (msg)
                     (setvar ""OSMODE"" old-osmode)
                     (setvar ""CMDECHO"" old-cmdecho)
                     (princ (strcat ""\n已中断: "" (if msg msg ""未知"")))
                     (princ)))
     (setvar ""CMDECHO"" 0)
     ;; ... 原有逻辑 ...
     (setvar ""OSMODE"" old-osmode)
     (setvar ""CMDECHO"" old-cmdecho)
     (princ))

3. 注意：*error* 必须是局部的（放在 / 后面），否则会污染全局。
4. 改完用 ide_lisp_check 检查，0 错误再交付；缩进用 ide_lisp_format 归位。
5. 只改需要保护的地方，不要顺手重排整个文件。";

            public const string AutoLispDclDialog =
@"---
name: autolisp-dcl-dialog
description: 新建一个 DCL 对话框并写出对应的 AutoLISP 调用代码（含 action_tile 取值与校验）
tools: ide_dcl_new, ide_dcl_parse, ide_dcl_render, ide_lisp_check
---
目标：给 {project} 加一个对话框，功能是：{args}

步骤：
1. 用 ide_dcl_new 取骨架（或直接写），DCL 里用的 key 一律小写、用下划线。
2. 结构建议：dialog → column → boxed_column(参数) / row(每行一个 edit_box 或 popup_list) / errtile / ok_cancel。
   · 需要用户输入的控件必须带 key；
   · 不要写绝对坐标（DCL 没有 x/y），宽高用 width/height/edit_width。
3. 用 ide_dcl_parse 确认能解析、key 清单符合预期；用 ide_dcl_render 渲染成 PNG 看一眼布局。
4. 写 AutoLISP 侧：
   · (setq dcl-id (load_dialog ""xxx.dcl"")) → (new_dialog ""dlg"" dcl-id)；
   · action_tile 里统一 (setq cfg (list ...)) 收集值，确定按钮用 done_dialog 1；
   · 取消/关闭按钮 done_dialog 0；最后 (unload_dialog dcl-id)。
   · 输入校验失败时 (set_tile ""errtile"" ""提示"") 并 return，不要直接退出。
5. 交付前 ide_lisp_check 必须 0 错误。";

            public const string AutoLispReview =
@"---
name: autolisp-review
description: 按本工程规则审查 AutoLISP（未定义函数、局部/全局变量、*error*、重复定义、性能陷阱）
tools: ide_read_file, ide_lisp_check, ide_lisp_outline, ide_lisp_docs
---
目标：审查 {file}，按严重度列出问题，每条给出行号与改法。只报真问题，不要凑数量。

必查项：
1. 变量作用域：defun 参数表里没写进 / 的临时变量 → 会变成全局，重复调用互相污染。
2. *error* 保护：有 (command ...) 或 (setvar ...) 的命令是否都做了恢复。
3. 重复定义：同一函数在多处 defun（本工程 LSP040 会警告）。
4. 未定义函数：调用了但工程里找不到定义、也查不到内建文档的（先用 ide_lisp_docs 确认）。
5. 命令回显与选择集：ssget 之后是否 ssfree？(command) 前后是否处理 CMDECHO。
6. 字符串/数值转换：(itoa)/(atof) 混用导致的隐式转换错误。
7. 性能：循环里反复 (ssget ""_X"") 或 (entget) 全表扫描。

输出格式：每条一行 `行号 · 等级(错误/警告/建议) · 问题 → 改法`，最后一行给总数。";

            public const string CSharpCommand =
@"---
name: csharp-autocad-command
description: 用 C#/.NET 写 AutoCAD 命令（CommandMethod、事务、选择集、错误处理），适配本项目 net4.8 与 net9 双栈
tools: ide_read_file, ide_write_file, ide_build
---
目标：在 {project} 里新增/修改一个 AutoCAD .NET 命令，功能：{args}

约定：
1. 命令入口：
   [CommandMethod(""FREEPRESS"", ""MYCMD"", CommandFlags.Modal)]
   public static void MyCmd() { ... }
   · 命名空间与项目一致；类名用名词，方法用动词。
2. 必须用事务取对象，且 using 里包住：
   using (Transaction tr = db.TransactionManager.StartTransaction()) { ... tr.Commit(); }
   文档：Application.DocumentManager.MdiActiveDocument；数据库：doc.Database。
3. 用户交互优先 Editor：ed.GetString / GetPoint / GetSelection；选择集用 SelectionFilter 而不是全库遍历。
4. 出错不要吞异常：包 try/catch，用 ed.WriteMessage 报可读信息；需要回滚就 tr.Abort()。
5. 兼容性：net4.8 目标不要用 C# 9+ 语法（record、target-typed new、顶层语句）；本项目同时有 net9 目标时注意条件编译。
6. 写完用 ide_build 构建，0 error 才算完成；CS 错误按文件行号修，不要改无关代码。";

            public const string GitCommit =
@"---
name: git-commit-message
description: 依据当前改动生成规范的提交信息（类型化标题 + 分点正文），并挑出该一起提交的文件
tools: ide_git_status, ide_git_diff, ide_git_log
---
目标：为当前工作区生成一条可直接用的 git 提交信息。

步骤：
1. ide_git_status 看改了哪些文件；ide_git_diff 看具体改了什么（不要只看文件名猜）。
2. 用 ide_git_log 看最近的提交风格，保持一致（本仓库是中文描述 + 具体模块名）。
3. 生成格式：
   第一行：<模块/范围>: <一句话做了什么>（不超过 72 字符，不加句号）
   空行
   正文：分点说明为什么改、影响面、验证方式（编译/自测/截图）。
4. 明确列出本次**应当提交**的文件清单，以及哪些不要提交（临时日志、bin/obj、ide_*.log）。
5. 不要写 ""update"" / ""fix bug"" 这类无信息量的标题。
6. 如果发现改动里混了不相关的东西，提示拆成多次提交并给出拆分方案。";
        }
    }
}
