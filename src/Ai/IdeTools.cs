using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using FreePress.Debugger.Core;
using FreePressIde.Dcl;
using FreePressIde.Features;
using FreePressIde.Editing;
using FreePressIde.Lisp;
using FreePressIde.Project;

namespace FreePressIde.Ai
{
    public sealed class IdeToolResult
    {
        public bool IsError;
        public string Text;

        public static IdeToolResult Ok(string text)
        {
            return new IdeToolResult { Text = text ?? string.Empty };
        }

        public static IdeToolResult Error(string text)
        {
            return new IdeToolResult { IsError = true, Text = text ?? string.Empty };
        }
    }

    public sealed class IdeTool
    {
        public string Name = string.Empty;
        public string Title = string.Empty;
        public string Description = string.Empty;
        /// <summary>JSON Schema（对象）。</summary>
        public string InputSchema = "{\"type\":\"object\",\"properties\":{}}";
        public Func<JsonElement, IdeToolResult> Handler;
        /// <summary>是否只能在有 UI 的 IDE 进程里用（MCP/CLI 下会返回说明）。</summary>
        public bool GuiOnly;
    }

    /// <summary>
    /// IDE 能力工具箱：MCP 服务器、CLI、IDE 内 AI 助手共用同一套实现。
    ///
    /// 这是"AI 与 IDE 互动"的唯一入口 —— 三个前台（stdio MCP / 命令行 / 聊天面板）
    /// 调同样的 handler，行为才可能一致，也才不会出现"面板里能做的事 MCP 里做不到"。
    /// </summary>
    public static class IdeToolRegistry
    {
        private static string _workspaceRoot = @"D:\FreePress";

        /// <summary>相对路径的解析基准（MCP/CLI 启动时可用 --cwd 指定）。赋值时统一成绝对路径。</summary>
        public static string WorkspaceRoot
        {
            get { return _workspaceRoot; }
            set
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    return;
                }
                try
                {
                    // 外部传进来的可能是 D:/FreePress 这种混合斜杠或相对路径，统一成 D:\FreePress
                    _workspaceRoot = Path.GetFullPath(value).TrimEnd('\\', '/');
                }
                catch
                {
                    _workspaceRoot = value;
                }
            }
        }

        // GUI 桥：只有在 IDE 进程里才被赋值，MCP/CLI 下为 null
        public static Func<string> GetActiveFile;
        public static Func<string, bool> OpenFileInIde;
        public static Action<string> InsertIntoEditor;
        public static Func<string> GetSelection;
        /// <summary>工程文件被工具改动后通知 IDE 刷新（仅 IDE 界面内赋值）。</summary>
        public static Action<string> ProjectFilesChanged;

        private static List<IdeTool> _tools;

        public static IList<IdeTool> All
        {
            get
            {
                if (_tools == null)
                {
                    _tools = IdeTools.Build();
                }
                return _tools;
            }
        }

        public static IdeTool Find(string name)
        {
            for (int i = 0; i < All.Count; i++)
            {
                if (string.Equals(All[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return All[i];
                }
            }
            return null;
        }

        public static IdeToolResult Invoke(string name, JsonElement arguments)
        {
            IdeTool tool = Find(name);
            if (tool == null)
            {
                return IdeToolResult.Error("未知工具: " + name + "。可用工具：" + string.Join(", ", All.Select(t => t.Name)));
            }
            if (tool.GuiOnly && OpenFileInIde == null)
            {
                return IdeToolResult.Error("工具 " + name + " 需要在 IDE 界面里运行（MCP/CLI 模式下没有 UI）。");
            }
            try
            {
                return tool.Handler != null ? tool.Handler(arguments) : IdeToolResult.Error("工具未实现: " + name);
            }
            catch (Exception ex)
            {
                return IdeToolResult.Error("工具 " + name + " 执行失败: " + ex.Message);
            }
        }

        /// <summary>MCP tools/list 与 OpenAI tools 参数都从这里生成，保证两边 schema 一致。</summary>
        public static string BuildToolsJson(bool openAiFormat)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, new JsonWriterOptions
                {
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                    Indented = false
                }))
                {
                    writer.WriteStartArray();
                    for (int i = 0; i < All.Count; i++)
                    {
                        IdeTool tool = All[i];
                        writer.WriteStartObject();
                        if (openAiFormat)
                        {
                            writer.WriteString("type", "function");
                            writer.WriteStartObject("function");
                        }
                        writer.WriteString("name", tool.Name);
                        writer.WriteString("description", tool.Description);
                        writer.WritePropertyName("inputSchema");
                        writer.WriteRawValue(string.IsNullOrWhiteSpace(tool.InputSchema)
                            ? "{\"type\":\"object\",\"properties\":{}}"
                            : tool.InputSchema);
                        if (openAiFormat)
                        {
                            writer.WriteEndObject();
                        }
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                }
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        public static string ResolvePath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return path;
            }
            path = path.Trim().Trim('"');
            try
            {
                if (!Path.IsPathRooted(path))
                {
                    path = Path.Combine(WorkspaceRoot ?? Directory.GetCurrentDirectory(), path);
                }
                return Path.GetFullPath(path);
            }
            catch
            {
                return path;
            }
        }
    }

    /// <summary>具体的工具实现。命名前缀统一用 ide_，方便模型识别这是本 IDE 的能力。</summary>
    public static class IdeTools
    {
        internal static readonly JsonSerializerOptions JsonOut = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static List<IdeTool> Build()
        {
            return new List<IdeTool>
            {
                Tool("ide_ping", "连通性检查",
                    "返回 IDE 版本、工作区根目录与工具数量。MCP/CLI 接入后先调它确认通道正常。",
                    "{\"type\":\"object\",\"properties\":{}}",
                    args => IdeToolResult.Ok("FreePress IDE 工具层 v1 · 工作区=" + IdeToolRegistry.WorkspaceRoot
                        + " · 工具数=" + IdeToolRegistry.All.Count
                        + " · 时间=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))),

                Tool("ide_active_document", "当前编辑器文档",
                    "返回 IDE 里当前激活文件的路径、语言、光标行与选中文本（仅 IDE 界面内可用）。",
                    "{\"type\":\"object\",\"properties\":{}}",
                    args =>
                    {
                        string file = IdeToolRegistry.GetActiveFile != null ? IdeToolRegistry.GetActiveFile() : null;
                        string selection = IdeToolRegistry.GetSelection != null ? IdeToolRegistry.GetSelection() : null;
                        return IdeToolResult.Ok(JsonSerializer.Serialize(new
                        {
                            file = file ?? string.Empty,
                            selection = selection ?? string.Empty
                        }, JsonOut));
                    }, true),

                Tool("ide_read_file", "读文件",
                    "读取文本文件；可指定行范围。超过 200KB 时只返回前 200KB 并提示。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\",\"description\":\"文件路径（可为相对工作区）\"},\"startLine\":{\"type\":\"integer\"},\"endLine\":{\"type\":\"integer\"}},\"required\":[\"path\"]}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        if (string.IsNullOrEmpty(path) || !File.Exists(path))
                        {
                            return IdeToolResult.Error("文件不存在: " + (path ?? "(空)"));
                        }
                        string text = ReadText(path);
                        int start = Int(args, "startLine", 0);
                        int end = Int(args, "endLine", 0);
                        bool truncated = false;
                        if (text.Length > 200000)
                        {
                            text = text.Substring(0, 200000);
                            truncated = true;
                        }
                        if (start > 0 || end > 0)
                        {
                            string[] lines = text.Replace("\r\n", "\n").Split('\n');
                            int from = Math.Max(1, start);
                            int to = end > 0 ? Math.Min(lines.Length, end) : lines.Length;
                            StringBuilder sb = new StringBuilder();
                            for (int i = from; i <= to && i <= lines.Length; i++)
                            {
                                sb.Append(i.ToString(CultureInfo.InvariantCulture).PadLeft(5))
                                  .Append("  ").AppendLine(lines[i - 1]);
                            }
                            text = sb.ToString();
                        }
                        return IdeToolResult.Ok((truncated ? "（文件过大，已截断到 200KB）\n" : string.Empty) + text);
                    }),

                Tool("ide_write_file", "写文件",
                    "写入 UTF-8（无 BOM）文本文件，必要时创建目录。返回写入的字节数与行数。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"content\":{\"type\":\"string\"},\"createDirectories\":{\"type\":\"boolean\"}},\"required\":[\"path\",\"content\"]}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        string content = Str(args, "content", string.Empty);
                        if (string.IsNullOrEmpty(path))
                        {
                            return IdeToolResult.Error("缺少 path");
                        }
                        string dir = Path.GetDirectoryName(path);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        {
                            if (!Bool(args, "createDirectories", true))
                            {
                                return IdeToolResult.Error("目录不存在: " + dir);
                            }
                            Directory.CreateDirectory(dir);
                        }
                        File.WriteAllText(path, content, new UTF8Encoding(false));
                        int lines = content.Length == 0 ? 0 : content.Replace("\r\n", "\n").Split('\n').Length;
                        return IdeToolResult.Ok("已写入 " + path + "（" + Encoding.UTF8.GetByteCount(content) + " 字节，"
                            + lines + " 行）");
                    }),

                Tool("ide_list_files", "列目录",
                    "列出目录下的文件；可按通配符过滤并递归。默认跳过 bin/obj/.git/node_modules。",
                    "{\"type\":\"object\",\"properties\":{\"directory\":{\"type\":\"string\"},\"pattern\":{\"type\":\"string\",\"description\":\"例如 *.lsp 或 *.*\"},\"recursive\":{\"type\":\"boolean\"},\"limit\":{\"type\":\"integer\"}},\"required\":[\"directory\"]}",
                    args =>
                    {
                        string dir = IdeToolRegistry.ResolvePath(Str(args, "directory", IdeToolRegistry.WorkspaceRoot));
                        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                        {
                            return IdeToolResult.Error("目录不存在: " + (dir ?? "(空)"));
                        }
                        string pattern = Str(args, "pattern", "*.*");
                        bool recursive = Bool(args, "recursive", false);
                        int limit = Int(args, "limit", 400);
                        List<string> files = new List<string>();
                        try
                        {
                            foreach (string file in Directory.EnumerateFiles(dir, pattern,
                                recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly))
                            {
                                if (IsIgnored(file))
                                {
                                    continue;
                                }
                                files.Add(file);
                                if (files.Count >= limit)
                                {
                                    break;
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            return IdeToolResult.Error("列目录失败: " + ex.Message);
                        }
                        files.Sort(StringComparer.OrdinalIgnoreCase);
                        StringBuilder sb = new StringBuilder();
                        sb.AppendLine("目录: " + dir + "（" + files.Count + " 个）");
                        for (int i = 0; i < files.Count; i++)
                        {
                            FileInfo info = new FileInfo(files[i]);
                            sb.Append(info.Length.ToString().PadLeft(9)).Append("  ")
                              .AppendLine(files[i].Substring(dir.Length).TrimStart('\\', '/'));
                        }
                        return IdeToolResult.Ok(sb.ToString());
                    }),

                Tool("ide_search", "全文搜索",
                    "在目录/工程里搜索文本（可正则）。返回 file:line: 内容，最多 maxResults 条。",
                    "{\"type\":\"object\",\"properties\":{\"query\":{\"type\":\"string\"},\"path\":{\"type\":\"string\"},\"regex\":{\"type\":\"boolean\"},\"glob\":{\"type\":\"string\",\"description\":\"文件通配符，如 *.lsp\"},\"maxResults\":{\"type\":\"integer\"}},\"required\":[\"query\"]}",
                    args =>
                    {
                        string query = Str(args, "query", null);
                        if (string.IsNullOrEmpty(query))
                        {
                            return IdeToolResult.Error("缺少 query");
                        }
                        string root = IdeToolRegistry.ResolvePath(Str(args, "path", IdeToolRegistry.WorkspaceRoot));
                        if (File.Exists(root))
                        {
                            root = Path.GetDirectoryName(root);
                        }
                        if (!Directory.Exists(root))
                        {
                            return IdeToolResult.Error("路径不存在: " + root);
                        }
                        string glob = Str(args, "glob", "*.*");
                        bool useRegex = Bool(args, "regex", false);
                        int max = Int(args, "maxResults", 120);
                        Regex regex = null;
                        if (useRegex)
                        {
                            try
                            {
                                regex = new Regex(query, RegexOptions.IgnoreCase);
                            }
                            catch (Exception ex)
                            {
                                return IdeToolResult.Error("正则无效: " + ex.Message);
                            }
                        }
                        StringBuilder sb = new StringBuilder();
                        int hits = 0;
                        foreach (string file in Directory.EnumerateFiles(root, glob, SearchOption.AllDirectories))
                        {
                            if (IsIgnored(file) || !IsTextFile(file))
                            {
                                continue;
                            }
                            string[] lines;
                            try
                            {
                                lines = ReadText(file).Replace("\r\n", "\n").Split('\n');
                            }
                            catch
                            {
                                continue;
                            }
                            for (int i = 0; i < lines.Length; i++)
                            {
                                bool match = regex != null
                                    ? regex.IsMatch(lines[i])
                                    : lines[i].IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                                if (!match)
                                {
                                    continue;
                                }
                                sb.Append(Path.GetFileName(file)).Append(':').Append(i + 1).Append(": ")
                                  .AppendLine(lines[i].Trim());
                                if (++hits >= max)
                                {
                                    return IdeToolResult.Ok(sb + "…（已到上限 " + max + " 条）");
                                }
                            }
                        }
                        return IdeToolResult.Ok(hits == 0 ? "没有匹配。" : sb.ToString());
                    }),

                Tool("ide_lisp_check", "AutoLISP 语法检查",
                    "检查 LISP 源码（给 path 或 text），返回错误/警告清单（含行列、代码、建议）。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"text\":{\"type\":\"string\"}}}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        string text = Str(args, "text", null);
                        if (text == null && !string.IsNullOrEmpty(path) && File.Exists(path))
                        {
                            text = ReadText(path);
                        }
                        if (text == null)
                        {
                            return IdeToolResult.Error("需要 path 或 text");
                        }
                        // 结构与语义一起查（括号/字符串 + 用户函数与内置函数的参数个数）。
                        LispCheckResult result = LispFileInspector.CheckText(text, false);
                        var diagnostics = result.Diagnostics.Select(d => new
                        {
                            line = d.Line,
                            column = d.Column,
                            severity = d.Severity.ToString(),
                            code = d.Code,
                            message = d.Message,
                            suggestion = d.Suggestion
                        }).ToList();
                        return IdeToolResult.Ok(JsonSerializer.Serialize(new
                        {
                            file = path ?? string.Empty,
                            lineCount = result.LineCount,
                            formCount = result.Forms.Count,
                            functionCount = result.Functions.Count,
                            commandCount = result.CommandCount,
                            errors = result.ErrorCount,
                            warnings = result.WarningCount,
                            diagnostics = diagnostics
                        }, JsonOut));
                    }),

                Tool("ide_lisp_format", "AutoLISP 格式化",
                    "格式化 LISP：style=narrow 按括号深度缩进；style=wide 把参数对齐到开括号。write=true 时直接写回文件。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"text\":{\"type\":\"string\"},\"style\":{\"type\":\"string\",\"enum\":[\"narrow\",\"wide\"]},\"write\":{\"type\":\"boolean\"}}}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        string text = Str(args, "text", null);
                        if (text == null && !string.IsNullOrEmpty(path) && File.Exists(path))
                        {
                            text = ReadText(path);
                        }
                        if (text == null)
                        {
                            return IdeToolResult.Error("需要 path 或 text");
                        }
                        bool wide = string.Equals(Str(args, "style", "narrow"), "wide", StringComparison.OrdinalIgnoreCase);
                        string error;
                        string formatted = LispEditorServices.FormatStyled(text, wide, out error);
                        if (!string.IsNullOrEmpty(error))
                        {
                            return IdeToolResult.Error("格式化失败: " + error);
                        }
                        if (Bool(args, "write", false) && !string.IsNullOrEmpty(path))
                        {
                            File.WriteAllText(path, formatted, new UTF8Encoding(false));
                            return IdeToolResult.Ok("已格式化并写回 " + path);
                        }
                        return IdeToolResult.Ok(formatted);
                    }),

                Tool("ide_lisp_outline", "AutoLISP 大纲",
                    "列出源码里的 defun / 命令定义（名称、行号、是否 C: 命令）。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"text\":{\"type\":\"string\"}}}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        string text = Str(args, "text", null);
                        if (text == null && !string.IsNullOrEmpty(path) && File.Exists(path))
                        {
                            text = ReadText(path);
                        }
                        if (text == null)
                        {
                            return IdeToolResult.Error("需要 path 或 text");
                        }
                        List<LispOutlineItem> outline = LispEditorServices.Outline(text);
                        return IdeToolResult.Ok(JsonSerializer.Serialize(outline.Select(o => new
                        {
                            name = o.Name,
                            line = o.Line,
                            isCommand = o.IsCommand
                        }), JsonOut));
                    }),

                Tool("ide_lisp_eval", "AutoLISP 求值",
                    "用 IDE 内置解释器执行一段 AutoLISP（不需要 AutoCAD），返回最后一个表达式的值。",
                    "{\"type\":\"object\",\"properties\":{\"code\":{\"type\":\"string\"},\"filePath\":{\"type\":\"string\"}},\"required\":[\"code\"]}",
                    args =>
                    {
                        string code = Str(args, "code", null);
                        if (string.IsNullOrEmpty(code))
                        {
                            return IdeToolResult.Error("缺少 code");
                        }
                        string file = IdeToolRegistry.ResolvePath(Str(args, "filePath", "<eval>"));
                        LispInterpreter interpreter = LispInterpreter.Current;
                        interpreter.KeepEnvironment = false;
                        string output = interpreter.ExecuteText(code, file);
                        return IdeToolResult.Ok(output ?? "nil");
                    }),

                Tool("ide_lisp_docs", "AutoLISP 函数文档",
                    "查内置函数库：签名、中文说明、参数、返回值、示例。",
                    "{\"type\":\"object\",\"properties\":{\"symbol\":{\"type\":\"string\"}},\"required\":[\"symbol\"]}",
                    args =>
                    {
                        string symbol = Str(args, "symbol", null);
                        if (string.IsNullOrEmpty(symbol))
                        {
                            return IdeToolResult.Error("缺少 symbol");
                        }
                        LispBuiltinFunction function = LispFunctionDatabase.Instance.Find(symbol);
                        if (function == null)
                        {
                            return IdeToolResult.Ok("函数库中没有 " + symbol + "（可能是自定义函数，可用 ide_search / ide_lisp_outline 查工程）。");
                        }
                        StringBuilder sb = new StringBuilder();
                        sb.AppendLine(function.Name).AppendLine("签名: " + function.Signature);
                        sb.AppendLine("返回: " + (string.IsNullOrEmpty(function.ReturnZh) ? function.ReturnType : function.ReturnZh));
                        sb.AppendLine("说明: " + function.DisplayDescription);
                        if (!string.IsNullOrEmpty(function.DisplayParameters))
                        {
                            sb.AppendLine("参数: " + function.DisplayParameters);
                        }
                        if (!string.IsNullOrEmpty(function.Example))
                        {
                            sb.AppendLine("示例:").AppendLine(function.Example);
                        }
                        return IdeToolResult.Ok(sb.ToString());
                    }),

                Tool("ide_lisp_complete", "AutoLISP 补全候选",
                    "按前缀返回补全候选（内置函数 + 片段），用于让模型知道有哪些可用函数。",
                    "{\"type\":\"object\",\"properties\":{\"prefix\":{\"type\":\"string\"},\"limit\":{\"type\":\"integer\"}},\"required\":[\"prefix\"]}",
                    args =>
                    {
                        string prefix = Str(args, "prefix", "");
                        int limit = Int(args, "limit", 40);
                        IList<LispCompletionItem> items = LispFunctionDatabase.Instance.GetCompletionItems(prefix, limit);
                        StringBuilder sb = new StringBuilder();
                        for (int i = 0; i < items.Count; i++)
                        {
                            sb.Append(items[i].Text);
                            if (!string.IsNullOrEmpty(items[i].Description))
                            {
                                sb.Append("  —  ").Append(Trim(items[i].Description, 80));
                            }
                            sb.AppendLine();
                        }
                        return IdeToolResult.Ok(items.Count == 0 ? "没有匹配 " + prefix : sb.ToString());
                    }),

                // ---------------- .NET / C# （与 LISP 对等的一套） ----------------
                Tool("ide_csharp_check", "C# 编译诊断",
                    "用 Roslyn 编译检查 C# 源码（给 path 或 text），返回错误/警告清单（行列 + 代码 + 消息）。"
                    + "只做语法与语义诊断，不写文件、不改变工程。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"text\":{\"type\":\"string\"}}}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        string text = Str(args, "text", null);
                        if (text == null && !string.IsNullOrEmpty(path) && File.Exists(path))
                        {
                            text = ReadText(path);
                        }
                        if (text == null)
                        {
                            return IdeToolResult.Error("需要 path 或 text");
                        }
                        List<Editing.CompileIssue> issues = Editing.RoslynDiagnostics.GetDiagnostics(text);
                        if (issues.Count == 0)
                        {
                            return IdeToolResult.Ok("诊断通过：没有错误或警告。");
                        }
                        var payload = issues.Select(i => new
                        {
                            severity = i.Severity.ToString(),
                            id = i.Id,
                            line = i.StartLine,
                            column = i.StartChar + 1,
                            message = i.Message
                        }).ToList();
                        int errors = issues.Count(i => i.Severity == Editing.DiagnosticSeverity.Error);
                        return IdeToolResult.Ok(
                            "共 " + issues.Count + " 条（错误 " + errors + "）：\n"
                            + JsonSerializer.Serialize(payload,
                                new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                    }),

                Tool("ide_csharp_outline", "C# 大纲",
                    "列出 C# 文件里的命名空间/类型/方法/属性/字段（带行号），用于让模型快速掌握文件结构。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"text\":{\"type\":\"string\"}}}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        string text = Str(args, "text", null);
                        if (text == null && !string.IsNullOrEmpty(path) && File.Exists(path))
                        {
                            text = ReadText(path);
                        }
                        if (text == null)
                        {
                            return IdeToolResult.Error("需要 path 或 text");
                        }
                        return IdeToolResult.Ok(Editing.CSharpOutline.Describe(text));
                    }),

                Tool("ide_csharp_complete", "C# 补全候选",
                    "按前缀返回 C# 关键字与文档内声明的成员名（用于让模型知道当前上下文里有哪些可用成员）。",
                    "{\"type\":\"object\",\"properties\":{\"text\":{\"type\":\"string\"},\"offset\":{\"type\":\"integer\"},\"prefix\":{\"type\":\"string\"}},\"required\":[\"text\"]}",
                    args =>
                    {
                        string text = Str(args, "text", "");
                        int offset = Int(args, "offset", text.Length);
                        string prefix = Str(args, "prefix", "");
                        if (offset < 0 || offset > text.Length)
                        {
                            offset = text.Length;
                        }
                        List<string> items = Editing.RoslynCompletion.GetCompletion(text, offset, prefix);
                        return IdeToolResult.Ok(items.Count == 0
                            ? "没有匹配 " + prefix
                            : string.Join(Environment.NewLine, items.Take(200).ToArray()));
                    }),

                Tool("ide_xaml_check", "XAML 结构检查",
                    "检查 XAML 是否格式良好，并列出控件类型、x:Name、事件绑定与资源引用统计。"
                    + "改 XAML 前先跑一次，能避免引用到不存在的处理函数。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"text\":{\"type\":\"string\"}}}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        string text = Str(args, "text", null);
                        if (text == null && !string.IsNullOrEmpty(path) && File.Exists(path))
                        {
                            text = ReadText(path);
                        }
                        if (text == null)
                        {
                            return IdeToolResult.Error("需要 path 或 text");
                        }
                        return IdeToolResult.Ok(Xaml.XamlInspector.Describe(text));
                    }),

                Tool("ide_dotnet_build", "编译 .NET 工程",
                    "对 .csproj/.sln 执行 dotnet build，返回成败、错误/警告摘要。禁止在构建进行中并行调用。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"configuration\":{\"type\":\"string\"},\"timeoutSeconds\":{\"type\":\"integer\"}},\"required\":[\"path\"]}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        if (string.IsNullOrEmpty(path) || !File.Exists(path))
                        {
                            return IdeToolResult.Error("找不到工程文件: " + path);
                        }
                        string configuration = Str(args, "configuration", "Debug");
                        int timeout = Int(args, "timeoutSeconds", 300);
                        return RunDotNet("build", path, configuration, timeout);
                    }),

                Tool("ide_dotnet_run", "运行 .NET 工程",
                    "对 .csproj 执行 dotnet run（含超时保护），返回控制台输出。GUI 程序可能阻塞，请给 timeoutSeconds。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"configuration\":{\"type\":\"string\"},\"timeoutSeconds\":{\"type\":\"integer\"}},\"required\":[\"path\"]}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        if (string.IsNullOrEmpty(path) || !File.Exists(path))
                        {
                            return IdeToolResult.Error("找不到工程文件: " + path);
                        }
                        string configuration = Str(args, "configuration", "Debug");
                        int timeout = Int(args, "timeoutSeconds", 60);
                        return RunDotNet("run", path, configuration, timeout);
                    }),

                Tool("ide_obfuscate_lisp", "AutoLISP 保护（去注释/压缩/形参混淆）",
                    "把 .lsp 处理成低可读性版本（等级 1-3），产物通过等价校验后才写盘。返回产物路径与体积变化。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"outputPath\":{\"type\":\"string\"},\"level\":{\"type\":\"integer\"}},\"required\":[\"path\"]}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        if (string.IsNullOrEmpty(path) || !File.Exists(path))
                        {
                            return IdeToolResult.Error("找不到文件: " + path);
                        }
                        int level = Math.Max(1, Math.Min(3, Int(args, "level", 2)));
                        string output = IdeToolRegistry.ResolvePath(Str(args, "outputPath", null));
                        if (string.IsNullOrEmpty(output))
                        {
                            output = Path.Combine(Path.GetDirectoryName(path) ?? ".",
                                "protected", Path.GetFileName(path));
                        }
                        Security.LispPackResult result = Security.LispPacker.ProtectFile(
                            path, output, (Security.LispProtectionLevel)level);
                        return result.Success ? IdeToolResult.Ok(result.Message) : IdeToolResult.Error(result.Message);
                    }),

                Tool("ide_obfuscate_dotnet", "混淆 .NET 程序集",
                    "用 ConfuserEx 按等级（1 轻 / 2 标准 / 3 强）混淆 dll/exe，输出到指定目录。耗时较长。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"outputDir\":{\"type\":\"string\"},\"level\":{\"type\":\"integer\"},\"excludeNamespaces\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}}},\"required\":[\"path\"]}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        if (string.IsNullOrEmpty(path) || !File.Exists(path))
                        {
                            return IdeToolResult.Error("找不到程序集: " + path);
                        }
                        int level = Math.Max(1, Math.Min(3, Int(args, "level", 2)));
                        string outputDir = IdeToolRegistry.ResolvePath(Str(args, "outputDir", null));
                        var excludes = new List<string>();
                        JsonElement excludeNode;
                        if (args.TryGetProperty("excludeNamespaces", out excludeNode)
                            && excludeNode.ValueKind == JsonValueKind.Array)
                        {
                            foreach (JsonElement item in excludeNode.EnumerateArray())
                            {
                                if (item.ValueKind == JsonValueKind.String)
                                {
                                    excludes.Add(item.GetString());
                                }
                            }
                        }
                        Security.DotNetObfuscateResult result = Security.DotNetObfuscator.Run(
                            path, outputDir, (Security.DotNetProtectionLevel)level, excludes, null, 600);
                        return result.Success ? IdeToolResult.Ok(result.Message) : IdeToolResult.Error(result.Message);
                    }),

                Tool("ide_dcl_parse", "DCL 解析",
                    "解析 DCL（给 text 或 path），返回 dialog 列表、控件数、key 清单与缩进结构。",
                    "{\"type\":\"object\",\"properties\":{\"text\":{\"type\":\"string\"},\"path\":{\"type\":\"string\"}}}",
                    args =>
                    {
                        string text = Str(args, "text", null);
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        if (text == null && !string.IsNullOrEmpty(path) && File.Exists(path))
                        {
                            text = ReadText(path);
                        }
                        if (text == null)
                        {
                            return IdeToolResult.Error("需要 text 或 path");
                        }
                        DclDocument document;
                        string error;
                        if (!FreePressIde.Dcl.DclParser.TryParse(text, out document, out error))
                        {
                            return IdeToolResult.Error("DCL 解析失败: " + error);
                        }
                        return IdeToolResult.Ok(JsonSerializer.Serialize(new
                        {
                            file = path ?? string.Empty,
                            dialogs = document.Dialogs.Select(d => new
                            {
                                name = d.Name,
                                label = d.Label,
                                tiles = CountTiles(d),
                                keys = KeysOf(d)
                            }),
                            structure = document.Describe()
                        }, JsonOut));
                    }),

                Tool("ide_dcl_extract", "提取 LISP 内嵌 DCL",
                    "从 AutoLISP 源码里提取 (write-line \"...\") 拼出的 DCL；动态 strcat 行会单独报出来。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"text\":{\"type\":\"string\"}}}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        string text = Str(args, "text", null);
                        if (text == null && !string.IsNullOrEmpty(path) && File.Exists(path))
                        {
                            text = ReadText(path);
                        }
                        if (text == null)
                        {
                            return IdeToolResult.Error("需要 path 或 text");
                        }
                        List<EmbeddedDcl> items = DclExtractor.FromLisp(text, path);
                        if (items.Count == 0)
                        {
                            return IdeToolResult.Ok("没有找到 (write-line \"...\") 形式的 DCL。");
                        }
                        return IdeToolResult.Ok(JsonSerializer.Serialize(items.Select(i => new
                        {
                            name = i.Name,
                            startLine = i.StartLine,
                            endLine = i.EndLine,
                            staticLines = i.StaticLines,
                            dynamicLines = i.DynamicLines,
                            dynamicSamples = i.DynamicSamples,
                            source = i.Source
                        }), JsonOut));
                    }),

                Tool("ide_dcl_format", "DCL 格式化",
                    "把 DCL 重新排版（2 空格缩进、属性一行一条）。write=true 时写回文件。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"text\":{\"type\":\"string\"},\"write\":{\"type\":\"boolean\"}}}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        string text = Str(args, "text", null);
                        if (text == null && !string.IsNullOrEmpty(path) && File.Exists(path))
                        {
                            text = ReadText(path);
                        }
                        if (text == null)
                        {
                            return IdeToolResult.Error("需要 path 或 text");
                        }
                        DclDocument document;
                        string error;
                        if (!FreePressIde.Dcl.DclParser.TryParse(text, out document, out error))
                        {
                            return IdeToolResult.Error("DCL 解析失败: " + error);
                        }
                        string formatted = document.ToSource();
                        if (Bool(args, "write", false) && !string.IsNullOrEmpty(path))
                        {
                            File.WriteAllText(path, formatted, new UTF8Encoding(false));
                            return IdeToolResult.Ok("已格式化并写回 " + path);
                        }
                        return IdeToolResult.Ok(formatted);
                    }),

                Tool("ide_dcl_render", "DCL 渲染成图",
                    "把 DCL 离屏渲染为 PNG（不需要 AutoCAD），返回图片路径与尺寸。模型可据此确认布局是否合理。",
                    "{\"type\":\"object\",\"properties\":{\"text\":{\"type\":\"string\"},\"path\":{\"type\":\"string\"},\"outPath\":{\"type\":\"string\"},\"scale\":{\"type\":\"number\"},\"dialog\":{\"type\":\"string\"}}}",
                    args =>
                    {
                        string text = Str(args, "text", null);
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        if (text == null && !string.IsNullOrEmpty(path) && File.Exists(path))
                        {
                            text = ReadText(path);
                        }
                        if (text == null)
                        {
                            return IdeToolResult.Error("需要 text 或 path");
                        }
                        DclDocument document;
                        string error;
                        if (!FreePressIde.Dcl.DclParser.TryParse(text, out document, out error))
                        {
                            return IdeToolResult.Error("DCL 解析失败: " + error);
                        }
                        DclTile dialog = document.FindDialog(Str(args, "dialog", null));
                        if (dialog == null)
                        {
                            return IdeToolResult.Error("没有 dialog 可渲染");
                        }
                        string outPath = IdeToolRegistry.ResolvePath(Str(args, "outPath",
                            Path.Combine(Path.GetTempPath(), "freepress_dcl_preview.png")));
                        double scale = 1.0;
                        string scaleText = Str(args, "scale", null);
                        if (scaleText != null)
                        {
                            double.TryParse(scaleText, NumberStyles.Float, CultureInfo.InvariantCulture, out scale);
                        }
                        if (scale <= 0)
                        {
                            scale = 1.0;
                        }
                        DclRenderer.ExportPng(dialog, outPath, scale, false);
                        FileInfo info = new FileInfo(outPath);
                        return IdeToolResult.Ok("PNG: " + outPath + "（" + info.Length + " 字节，缩放 " + scale + "，dialog="
                            + (string.IsNullOrEmpty(dialog.Name) ? "(匿名)" : dialog.Name) + "）\n"
                            + DclRenderer.Describe(dialog));
                    }),

                Tool("ide_dcl_new", "DCL 模板",
                    "不带参数返回内置模板清单；带 template 名称返回该模板的 DCL 源码。",
                    "{\"type\":\"object\",\"properties\":{\"template\":{\"type\":\"string\"}}}",
                    args =>
                    {
                        string name = Str(args, "template", null);
                        IList<DclTemplates.Template> templates = DclTemplates.All();
                        if (string.IsNullOrEmpty(name))
                        {
                            StringBuilder sb = new StringBuilder();
                            for (int i = 0; i < templates.Count; i++)
                            {
                                sb.AppendLine("· " + templates[i].Name + " — " + templates[i].Description);
                            }
                            return IdeToolResult.Ok(sb.ToString());
                        }
                        for (int i = 0; i < templates.Count; i++)
                        {
                            if (string.Equals(templates[i].Name, name, StringComparison.OrdinalIgnoreCase))
                            {
                                return IdeToolResult.Ok(templates[i].Source);
                            }
                        }
                        return IdeToolResult.Error("没有模板 " + name + "。可用：" 
                            + string.Join(", ", templates.Select(t => t.Name)));
                    }),

                Tool("ide_project_info", "工程信息",
                    "识别路径是 C# 解决方案 / LISP 工程 / 文件夹，返回类型、根目录与源码文件清单。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"}},\"required\":[\"path\"]}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", IdeToolRegistry.WorkspaceRoot));
                        string error;
                        IdeProjectInfo info = IdeProjectInfo.Detect(path, out error);
                        if (info == null)
                        {
                            return IdeToolResult.Error(error ?? ("无法识别: " + path));
                        }
                        return IdeToolResult.Ok(JsonSerializer.Serialize(new
                        {
                            path = info.Path,
                            name = info.Name,
                            kind = info.KindText,
                            root = info.RootDirectory,
                            lispFileCount = info.LispFiles.Count,
                            lispFiles = info.LispFiles.Take(60).ToList(),
                            startupCommand = info.StartupCommand ?? string.Empty
                        }, JsonOut));
                    }),

                Tool("ide_project_add_files", "把文件加入工程",
                    "把文件写进工程的工程文件（.prj/.fplisp 的 file=、csproj 的 Compile、vcxproj 的 ClCompile），不是只放磁盘。",
                    "{\"type\":\"object\",\"properties\":{\"project\":{\"type\":\"string\",\"description\":\"工程文件或工程目录\"},\"files\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}}},\"required\":[\"project\",\"files\"]}",
                    args =>
                    {
                        string projectFile = ResolveProjectFile(Str(args, "project", null));
                        if (projectFile == null)
                        {
                            return IdeToolResult.Error("工程文件不可编辑（目录工程会自动包含文件）。");
                        }
                        List<string> files = StrList(args, "files", IdeToolRegistry.WorkspaceRoot);
                        if (files.Count == 0)
                        {
                            return IdeToolResult.Error("缺少 files");
                        }
                        files = files.Select(IdeToolRegistry.ResolvePath).ToList();
                        ProjectEditResult result = ProjectFileEditor.AddFiles(projectFile, files);
                        NotifyProjectChanged(projectFile);
                        return IdeToolResult.Ok(result.Message + "\n" + string.Join("\n", result.Details));
                    }),

                Tool("ide_project_remove_files", "从工程移除文件",
                    "从工程文件里删掉文件引用（磁盘文件保留）。",
                    "{\"type\":\"object\",\"properties\":{\"project\":{\"type\":\"string\"},\"files\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}}},\"required\":[\"project\",\"files\"]}",
                    args =>
                    {
                        string projectFile = ResolveProjectFile(Str(args, "project", null));
                        if (projectFile == null)
                        {
                            return IdeToolResult.Error("工程文件不可编辑。");
                        }
                        List<string> files = StrList(args, "files", IdeToolRegistry.WorkspaceRoot);
                        ProjectEditResult result = ProjectFileEditor.RemoveFiles(projectFile, files);
                        NotifyProjectChanged(projectFile);
                        return IdeToolResult.Ok(result.Message + "\n" + string.Join("\n", result.Details));
                    }),

                Tool("ide_project_rename_file", "重命名工程里的文件",
                    "移动磁盘文件并同步所有工程引用（.prj / csproj / vcxproj），避免改名后构建少文件。",
                    "{\"type\":\"object\",\"properties\":{\"project\":{\"type\":\"string\"},\"oldPath\":{\"type\":\"string\"},\"newPath\":{\"type\":\"string\"}},\"required\":[\"project\",\"oldPath\",\"newPath\"]}",
                    args =>
                    {
                        string projectFile = ResolveProjectFile(Str(args, "project", null));
                        string oldPath = IdeToolRegistry.ResolvePath(Str(args, "oldPath", null));
                        string newPath = IdeToolRegistry.ResolvePath(Str(args, "newPath", null));
                        if (projectFile == null || string.IsNullOrEmpty(oldPath) || string.IsNullOrEmpty(newPath))
                        {
                            return IdeToolResult.Error("参数不完整。");
                        }
                        if (!File.Exists(oldPath))
                        {
                            return IdeToolResult.Error("源文件不存在: " + oldPath);
                        }
                        if (File.Exists(newPath))
                        {
                            return IdeToolResult.Error("目标已存在: " + newPath);
                        }
                        File.Move(oldPath, newPath);
                        ProjectEditResult result = ProjectFileEditor.ReplacePath(projectFile, oldPath, newPath);
                        NotifyProjectChanged(projectFile);
                        return IdeToolResult.Ok("已重命名并同步引用。\n" + result.Message);
                    }),

                Tool("ide_project_preflight", "工程体检",
                    "检查 SDK / 工具链 / 工程引用，返回错误、警告与可一键修复项。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"}},\"required\":[\"path\"]}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", IdeToolRegistry.WorkspaceRoot));
                        List<PreflightIssue> issues = ProjectPreflight.Check(path);
                        StringBuilder sb = new StringBuilder();
                        sb.AppendLine("工程体检: " + path);
                        foreach (PreflightIssue issue in issues)
                        {
                            sb.AppendLine(issue.ToString()
                                + (string.IsNullOrEmpty(issue.FixId) ? string.Empty : "  [可修复：" + issue.FixLabel + "]"));
                        }
                        return IdeToolResult.Ok(sb.ToString());
                    }),

                Tool("ide_build", "构建 / 检查工程",
                    "对 LISP 工程做一次完整语法检查，返回错误数、警告数与问题清单。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"}}}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", IdeToolRegistry.WorkspaceRoot));
                        string error;
                        IdeProjectInfo info = IdeProjectInfo.Detect(path, out error);
                        if (info == null || info.LispFiles.Count == 0)
                        {
                            return IdeToolResult.Error("没有可检查的 LISP 文件: " + (error ?? path));
                        }
                        StringBuilder lines = new StringBuilder();
                        LispBuildService.BuildSummary summary = LispBuildService.CheckProject(
                            info.LispFiles, null, line => lines.AppendLine(line));
                        return IdeToolResult.Ok(lines + summary.ToText());
                    }),

                Tool("ide_open_in_ide", "在 IDE 里打开文件",
                    "让正在运行的 IDE 打开某个文件并跳到指定行（仅 IDE 界面内可用）。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"line\":{\"type\":\"integer\"}},\"required\":[\"path\"]}",
                    args =>
                    {
                        string path = IdeToolRegistry.ResolvePath(Str(args, "path", null));
                        if (string.IsNullOrEmpty(path))
                        {
                            return IdeToolResult.Error("缺少 path");
                        }
                        bool ok = IdeToolRegistry.OpenFileInIde != null && IdeToolRegistry.OpenFileInIde(path);
                        return ok ? IdeToolResult.Ok("已在 IDE 中打开 " + path) : IdeToolResult.Error("打开失败: " + path);
                    }, true),

                Tool("ide_insert_text", "插入文本到编辑器",
                    "把文本插入 IDE 当前光标处（常用于「让 AI 把代码放到我这儿」）（仅 IDE 界面内可用）。",
                    "{\"type\":\"object\",\"properties\":{\"text\":{\"type\":\"string\"}},\"required\":[\"text\"]}",
                    args =>
                    {
                        string text = Str(args, "text", string.Empty);
                        if (IdeToolRegistry.InsertIntoEditor == null)
                        {
                            return IdeToolResult.Error("当前没有活动编辑器。");
                        }
                        IdeToolRegistry.InsertIntoEditor(text);
                        return IdeToolResult.Ok("已插入 " + text.Length + " 个字符。");
                    }, true),

                // ---------------- Git（调用系统 git.exe） ----------------
                Tool("ide_git_status", "Git 状态",
                    "当前分支、领先/落后远端数量、变更清单（含未跟踪文件，中文路径不乱码）。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"json\":{\"type\":\"boolean\"}}}",
                    args =>
                    {
                        string root = GitRoot(args, out string gitError);
                        if (root == null)
                        {
                            return IdeToolResult.Error(gitError);
                        }
                        List<Features.GitFileChange> changes = GitService.Status(root);
                        int ahead, behind;
                        List<GitService.BranchInfo> branches = GitService.Branches(root, out ahead, out behind);
                        string branch = GitService.CurrentBranch(root);
                        if (Bool(args, "json", false))
                        {
                            return IdeToolResult.Ok(JsonSerializer.Serialize(new
                            {
                                repo = root,
                                branch = branch,
                                ahead = ahead,
                                behind = behind,
                                branches = branches.Select(b => b.Name).ToList(),
                                clean = changes.Count == 0,
                                changes = changes.Select(c => new
                                {
                                    path = c.Path,
                                    originalPath = c.OriginalPath,
                                    code = c.CodeText,
                                    kind = c.KindText,
                                    staged = c.IsStaged,
                                    untracked = c.IsUntracked
                                }).ToList()
                            }, JsonOut));
                        }
                        StringBuilder sb = new StringBuilder();
                        sb.AppendLine("仓库: " + root);
                        sb.AppendLine("分支: " + branch + (ahead > 0 || behind > 0
                            ? "（领先 " + ahead + " / 落后 " + behind + "）" : string.Empty));
                        if (changes.Count == 0)
                        {
                            sb.AppendLine("工作区干净，没有未提交的改动。");
                        }
                        else
                        {
                            sb.AppendLine("变更 " + changes.Count + " 个：");
                            foreach (Features.GitFileChange change in changes)
                            {
                                sb.Append("  [").Append(change.CodeText).Append("] ")
                                  .Append(change.KindText).Append("  ")
                                  .AppendLine(change.DisplayPath);
                            }
                        }
                        return IdeToolResult.Ok(sb.ToString());
                    }),

                Tool("ide_git_diff", "Git 差异",
                    "看某个文件的改动。staged=true 看暂存区，否则看工作区（未跟踪文件直接给全文）。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},"
                    + "\"file\":{\"type\":\"string\"},\"staged\":{\"type\":\"boolean\"},"
                    + "\"context\":{\"type\":\"integer\"}},\"required\":[\"file\"]}",
                    args =>
                    {
                        string root = GitRoot(args, out string gitError);
                        if (root == null)
                        {
                            return IdeToolResult.Error(gitError);
                        }
                        string file = Str(args, "file", null);
                        if (string.IsNullOrEmpty(file))
                        {
                            return IdeToolResult.Error("缺少 file");
                        }
                        return IdeToolResult.Ok(GitService.Diff(root, RelPath(root, file),
                            Bool(args, "staged", false), Int(args, "context", 3)));
                    }),

                Tool("ide_git_log", "Git 日志",
                    "最近提交（哈希/作者/日期/标题），可按文件过滤。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},"
                    + "\"count\":{\"type\":\"integer\"},\"file\":{\"type\":\"string\"}}}",
                    args =>
                    {
                        string root = GitRoot(args, out string gitError);
                        if (root == null)
                        {
                            return IdeToolResult.Error(gitError);
                        }
                        string file = Str(args, "file", null);
                        List<GitService.CommitInfo> commits = GitService.Log(root, Int(args, "count", 20),
                            string.IsNullOrEmpty(file) ? null : RelPath(root, file));
                        if (commits.Count == 0)
                        {
                            return IdeToolResult.Ok("（还没有提交，或路径不在仓库内）");
                        }
                        StringBuilder sb = new StringBuilder();
                        foreach (GitService.CommitInfo commit in commits)
                        {
                            sb.Append(commit.Hash).Append("  ").Append(commit.Date).Append("  ")
                              .Append(commit.Author).Append("  ").AppendLine(commit.Subject);
                        }
                        return IdeToolResult.Ok(sb.ToString());
                    }),

                Tool("ide_git_stage", "暂存 / 取消暂存",
                    "把文件加入暂存区；staged=false 时取消暂存。all=true 处理全部（含未跟踪）。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},"
                    + "\"files\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}},"
                    + "\"all\":{\"type\":\"boolean\"},\"staged\":{\"type\":\"boolean\"}}}",
                    args =>
                    {
                        string root = GitRoot(args, out string gitError);
                        if (root == null)
                        {
                            return IdeToolResult.Error(gitError);
                        }
                        List<string> files = StrList(args, "files", root);
                        bool all = Bool(args, "all", false);
                        bool stage = Bool(args, "staged", true);
                        GitResult result = stage
                            ? GitService.Stage(root, files, all)
                            : GitService.Unstage(root, files, all);
                        return result.Ok
                            ? IdeToolResult.Ok((stage ? "已暂存 " : "已取消暂存 ")
                                + (all ? "全部改动" : string.Join(", ", files)))
                            : IdeToolResult.Error(result.Combined);
                    }),

                Tool("ide_git_commit", "Git 提交",
                    "提交暂存区的改动（stageAll=true 相当于 git commit -a）。提交信息支持多行。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},"
                    + "\"message\":{\"type\":\"string\"},\"stageAll\":{\"type\":\"boolean\"}},"
                    + "\"required\":[\"message\"]}",
                    args =>
                    {
                        string root = GitRoot(args, out string gitError);
                        if (root == null)
                        {
                            return IdeToolResult.Error(gitError);
                        }
                        GitResult result = GitService.Commit(root, Str(args, "message", null),
                            Bool(args, "stageAll", false));
                        return result.Ok ? IdeToolResult.Ok(result.Combined) : IdeToolResult.Error(result.Combined);
                    }),

                Tool("ide_git_branch", "Git 分支",
                    "列分支（标出当前分支与上游）、领先/落后数量。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"}}}",
                    args =>
                    {
                        string root = GitRoot(args, out string gitError);
                        if (root == null)
                        {
                            return IdeToolResult.Error(gitError);
                        }
                        int ahead, behind;
                        List<GitService.BranchInfo> branches = GitService.Branches(root, out ahead, out behind);
                        StringBuilder sb = new StringBuilder();
                        sb.AppendLine("当前: " + GitService.CurrentBranch(root)
                            + "（领先 " + ahead + " / 落后 " + behind + "）");
                        foreach (GitService.BranchInfo branch in branches)
                        {
                            sb.Append(branch.IsCurrent ? "* " : "  ").Append(branch.Name);
                            if (!string.IsNullOrEmpty(branch.Upstream))
                            {
                                sb.Append("  → ").Append(branch.Upstream);
                            }
                            sb.AppendLine();
                        }
                        return IdeToolResult.Ok(sb.ToString());
                    }),

                Tool("ide_git_checkout", "切换 / 新建分支",
                    "切到 branch；create=true 时新建并切过去。有未提交改动时 git 会拒绝，属于正常保护。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},"
                    + "\"branch\":{\"type\":\"string\"},\"create\":{\"type\":\"boolean\"}},"
                    + "\"required\":[\"branch\"]}",
                    args =>
                    {
                        string root = GitRoot(args, out string gitError);
                        if (root == null)
                        {
                            return IdeToolResult.Error(gitError);
                        }
                        GitResult result = GitService.Checkout(root, Str(args, "branch", null),
                            Bool(args, "create", false));
                        return result.Ok
                            ? IdeToolResult.Ok("已切到 " + GitService.CurrentBranch(root))
                            : IdeToolResult.Error(result.Combined);
                    }),

                Tool("ide_git_blame", "Git 逐行责问",
                    "标注指定行范围最后一次改动的提交/作者/时间，回答“这行是谁写的”。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},"
                    + "\"file\":{\"type\":\"string\"},\"from\":{\"type\":\"integer\"},"
                    + "\"to\":{\"type\":\"integer\"}},\"required\":[\"file\"]}",
                    args =>
                    {
                        string root = GitRoot(args, out string gitError);
                        if (root == null)
                        {
                            return IdeToolResult.Error(gitError);
                        }
                        string file = Str(args, "file", null);
                        if (string.IsNullOrEmpty(file))
                        {
                            return IdeToolResult.Error("缺少 file");
                        }
                        return IdeToolResult.Ok(GitService.Blame(root, RelPath(root, file),
                            Int(args, "from", 1), Int(args, "to", 40)));
                    }),

                Tool("ide_git_history", "Git 文件历史",
                    "某文件的提交历史（--follow，改名之前的记录也会跟出来）。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},"
                    + "\"file\":{\"type\":\"string\"},\"count\":{\"type\":\"integer\"}},"
                    + "\"required\":[\"file\"]}",
                    args =>
                    {
                        string root = GitRoot(args, out string gitError);
                        if (root == null)
                        {
                            return IdeToolResult.Error(gitError);
                        }
                        string file = Str(args, "file", null);
                        if (string.IsNullOrEmpty(file))
                        {
                            return IdeToolResult.Error("缺少 file");
                        }
                        List<GitService.CommitInfo> commits =
                            GitService.FileHistory(root, RelPath(root, file), Int(args, "count", 20));
                        if (commits.Count == 0)
                        {
                            return IdeToolResult.Ok("没有历史记录（文件可能还没提交）");
                        }
                        StringBuilder sb = new StringBuilder();
                        foreach (GitService.CommitInfo commit in commits)
                        {
                            sb.Append(commit.Hash).Append("  ").Append(commit.Date).Append("  ")
                              .Append(commit.Author).Append("  ").AppendLine(commit.Subject);
                        }
                        return IdeToolResult.Ok(sb.ToString());
                    }),

                Tool("ide_git_sync", "Git 拉取 / 推送 / 暂存现场",
                    "action=pull|push|stash|stash-pop|init。pull 用 --ff-only（不产生意外的合并提交）。",
                    "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},"
                    + "\"action\":{\"type\":\"string\",\"enum\":[\"pull\",\"push\",\"stash\",\"stash-pop\",\"init\"]},"
                    + "\"message\":{\"type\":\"string\"}},\"required\":[\"action\"]}",
                    args =>
                    {
                        string target = IdeToolRegistry.ResolvePath(Str(args, "path", IdeToolRegistry.WorkspaceRoot));
                        string action = (Str(args, "action", "pull") ?? "pull").ToLowerInvariant();
                        string root;
                        if (action == "init")
                        {
                            if (!GitService.Available)
                            {
                                return IdeToolResult.Error("未找到 git.exe（安装 Git for Windows 或加入 PATH）。");
                            }
                            GitResult initResult = GitService.Init(target);
                            return initResult.Ok
                                ? IdeToolResult.Ok("已在 " + target + " 初始化仓库。")
                                : IdeToolResult.Error(initResult.Combined);
                        }
                        string gitError;
                        root = GitRoot(args, out gitError);
                        if (root == null)
                        {
                            return IdeToolResult.Error(gitError);
                        }
                        GitResult result;
                        switch (action)
                        {
                            case "push":
                                result = GitService.Push(root);
                                break;
                            case "stash":
                                result = GitService.Stash(root, Str(args, "message", null), false);
                                break;
                            case "stash-pop":
                                result = GitService.Stash(root, null, true);
                                break;
                            default:
                                result = GitService.Pull(root);
                                break;
                        }
                        return result.Ok ? IdeToolResult.Ok(result.Combined) : IdeToolResult.Error(result.Combined);
                    }),

                // ---------------- 技能（Skill） ----------------
                Tool("ide_skill_list", "技能清单",
                    "列出可用技能（工程级 > 用户级 > 内置，同名覆盖）。技能 = 提示词 + 建议工具，"
                    + "可被 AI 面板、MCP 客户端（prompts）、HTTP API、CLI 复用。",
                    "{\"type\":\"object\",\"properties\":{\"query\":{\"type\":\"string\"},\"json\":{\"type\":\"boolean\"}}}",
                    args =>
                    {
                        IList<Skill> skills = SkillLibrary.Search(Str(args, "query", null));
                        if (Bool(args, "json", false))
                        {
                            return IdeToolResult.Ok(JsonSerializer.Serialize(skills.Select(s => new
                            {
                                name = s.Name,
                                description = s.Description,
                                tools = s.Tools,
                                scope = s.Scope
                            }).ToList(), JsonOut));
                        }
                        StringBuilder sb = new StringBuilder();
                        foreach (Skill skill in skills)
                        {
                            sb.Append("· ").Append(skill.Name).Append("  [").Append(skill.Scope).Append("]  ")
                              .AppendLine(skill.Description ?? string.Empty);
                        }
                        if (skills.Count == 0)
                        {
                            sb.AppendLine("还没有技能。用 ide_skill_new 创建，或把技能放到 "
                                + SkillLibrary.ProjectRoot);
                        }
                        return IdeToolResult.Ok(sb.ToString());
                    }),

                Tool("ide_skill_show", "查看技能",
                    "返回技能全文（front-matter + 提示词主体 + 附加文件清单）。",
                    "{\"type\":\"object\",\"properties\":{\"name\":{\"type\":\"string\"}},\"required\":[\"name\"]}",
                    args =>
                    {
                        Skill skill = SkillLibrary.Find(Str(args, "name", null));
                        if (skill == null)
                        {
                            return IdeToolResult.Error("没有这个技能。可用："
                                + string.Join(", ", SkillLibrary.All().Select(s => s.Name)));
                        }
                        StringBuilder sb = new StringBuilder();
                        sb.AppendLine("name: " + skill.Name);
                        sb.AppendLine("description: " + (skill.Description ?? string.Empty));
                        sb.AppendLine("tools: " + (skill.Tools ?? string.Empty));
                        sb.AppendLine("scope: " + skill.Scope);
                        sb.AppendLine("path: " + (skill.Path ?? "(内置)"));
                        if (skill.Files.Count > 0)
                        {
                            sb.AppendLine("files: " + string.Join(", ", skill.Files.Select(Path.GetFileName)));
                        }
                        sb.AppendLine();
                        sb.AppendLine(skill.Body);
                        return IdeToolResult.Ok(sb.ToString());
                    }),

                Tool("ide_skill_apply", "套用技能",
                    "把技能渲染成可直接发给模型的提示词：替换 {file} {selection} {project} {args} 占位符。"
                    + "外部 agent 想复用本工程的“做事方法”时调它。",
                    "{\"type\":\"object\",\"properties\":{\"name\":{\"type\":\"string\"},"
                    + "\"args\":{\"type\":\"string\"},\"file\":{\"type\":\"string\"},\"selection\":{\"type\":\"string\"}},"
                    + "\"required\":[\"name\"]}",
                    args =>
                    {
                        Skill skill = SkillLibrary.Find(Str(args, "name", null));
                        if (skill == null)
                        {
                            return IdeToolResult.Error("没有这个技能: " + Str(args, "name", string.Empty));
                        }
                        string file = Str(args, "file", null);
                        if (!string.IsNullOrEmpty(file))
                        {
                            file = IdeToolRegistry.ResolvePath(file);
                        }
                        string selection = Str(args, "selection", string.Empty);
                        if (string.IsNullOrEmpty(selection) && IdeToolRegistry.GetSelection != null)
                        {
                            selection = IdeToolRegistry.GetSelection() ?? string.Empty;
                        }
                        return IdeToolResult.Ok(SkillLibrary.Render(
                            skill, Str(args, "args", string.Empty), file, selection,
                            IdeToolRegistry.WorkspaceRoot));
                    }),

                Tool("ide_skill_new", "新建技能",
                    "把一套做法沉淀成技能：scope=工程 写到 <工作区>\\skills，scope=用户 写到 ~/.freepress\\skills。",
                    "{\"type\":\"object\",\"properties\":{\"name\":{\"type\":\"string\"},"
                    + "\"description\":{\"type\":\"string\"},\"body\":{\"type\":\"string\"},"
                    + "\"tools\":{\"type\":\"string\"},\"scope\":{\"type\":\"string\",\"enum\":[\"工程\",\"用户\"]},"
                    + "\"from\":{\"type\":\"string\"},\"overwrite\":{\"type\":\"boolean\"}},"
                    + "\"required\":[\"name\"]}",
                    args =>
                    {
                        string name = Str(args, "name", null);
                        string body = Str(args, "body", null);
                        string description = Str(args, "description", null);
                        string tools = Str(args, "tools", null);
                        // from=已有技能名：以它为基础复制一份，用来把内置技能改成工程本地版本
                        Skill source = SkillLibrary.Find(Str(args, "from", null));
                        if (source != null)
                        {
                            if (string.IsNullOrEmpty(body)) body = source.Body;
                            if (string.IsNullOrEmpty(description)) description = source.Description;
                            if (string.IsNullOrEmpty(tools)) tools = source.Tools;
                        }
                        string message = SkillLibrary.Create(name, description, body, tools,
                            Str(args, "scope", "工程"), Bool(args, "overwrite", false));
                        bool ok = message.StartsWith("已创建", StringComparison.Ordinal);
                        return ok ? IdeToolResult.Ok(message) : IdeToolResult.Error(message);
                    }),

                Tool("ide_skill_delete", "删除技能",
                    "删除工程级/用户级技能（内置技能不可删）。",
                    "{\"type\":\"object\",\"properties\":{\"name\":{\"type\":\"string\"}},\"required\":[\"name\"]}",
                    args =>
                    {
                        string message = SkillLibrary.Delete(Str(args, "name", null));
                        return message.StartsWith("已删除", StringComparison.Ordinal)
                            ? IdeToolResult.Ok(message) : IdeToolResult.Error(message);
                    }),

                Tool("ide_help", "帮助",
                    "说明本 IDE 的 MCP / LSP / CLI / HTTP API 用法，以及各工具的分工。",
                    "{\"type\":\"object\",\"properties\":{}}",
                    args => IdeToolResult.Ok(HelpText()))
            };
        }

        /// <summary>
        /// 跑 dotnet build / run，带超时。输出统一成 UTF-8 文本（dotnet 在中文系统上默认 GBK，
        /// 直接读会乱码 —— 用 StandardOutputEncoding 指定编码比事后转码可靠）。
        /// </summary>
        private static IdeToolResult RunDotNet(string verb, string projectPath, string configuration, int timeoutSeconds)
        {
            try
            {
                string arguments = verb + " \"" + projectPath + "\" -c " + configuration + " --nologo";
                if (verb == "run")
                {
                    arguments += " --no-build";
                }
                var info = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "dotnet",
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = new UTF8Encoding(false),
                    StandardErrorEncoding = new UTF8Encoding(false),
                    WorkingDirectory = Path.GetDirectoryName(projectPath) ?? IdeToolRegistry.WorkspaceRoot
                };
                var output = new StringBuilder();
                using (var process = new System.Diagnostics.Process { StartInfo = info })
                {
                    process.OutputDataReceived += (s, e) => { if (e.Data != null) { output.AppendLine(e.Data); } };
                    process.ErrorDataReceived += (s, e) => { if (e.Data != null) { output.AppendLine(e.Data); } };
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    if (!process.WaitForExit(Math.Max(5, timeoutSeconds) * 1000))
                    {
                        try { process.Kill(true); } catch { }
                        return IdeToolResult.Error("dotnet " + verb + " 超时（" + timeoutSeconds
                            + " 秒）已终止。已捕获输出：\n" + Trim(output.ToString(), 4000));
                    }
                    process.WaitForExit();
                    string text = output.ToString();
                    int errors = CountOccurrences(text, ": error ");
                    int warnings = CountOccurrences(text, ": warning ");
                    string header = "dotnet " + verb + " 结束：错误 " + errors + "，警告 " + warnings
                        + "（退出码 " + process.ExitCode + "）\n";
                    return errors > 0 || process.ExitCode != 0
                        ? IdeToolResult.Error(header + Trim(text, 6000))
                        : IdeToolResult.Ok(header + Trim(text, 6000));
                }
            }
            catch (Exception ex)
            {
                return IdeToolResult.Error("dotnet " + verb + " 失败: " + ex.GetType().Name + " " + ex.Message);
            }
        }

        private static int CountOccurrences(string text, string token)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(token))
            {
                return 0;
            }
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(token, index, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                count++;
                index += token.Length;
            }
            return count;
        }

        private static IdeTool Tool(string name, string title, string description, string schema,
            Func<JsonElement, IdeToolResult> handler, bool guiOnly = false)        {
            return new IdeTool
            {
                Name = name,
                Title = title,
                Description = title + " — " + description,
                InputSchema = schema,
                Handler = handler,
                GuiOnly = guiOnly
            };
        }

        internal static string HelpText()
        {
            return
                "FreePress IDE 的 AI 能力有四个入口，底层是同一批工具（" + IdeToolRegistry.All.Count + " 个 ide_*），能力完全一致：\n"
                + "\n"
                + "1) MCP（stdio，JSON-RPC 2.0）\n"
                + "   FreePressIde.exe --mcp\n"
                + "   客户端配置示例（Claude Desktop / Cursor / Cline 等）：\n"
                + "   { \"mcpServers\": { \"freepress\": {\n"
                + "       \"command\": \"D:\\\\FreePress\\\\IDE\\\\FreePressIde.exe\",\n"
                + "       \"args\": [\"--mcp\", \"--cwd\", \"D:\\\\FreePress\"] } } }\n"
                + "   技能通过 MCP 的 prompts/list / prompts/get 暴露，客户端里能直接点名调用。\n"
                + "\n"
                + "2) LSP（stdio，Content-Length 帧）\n"
                + "   FreePressIde.exe --lsp\n"
                + "   AutoLISP / DCL 的补全、悬停、跳定义、引用、重命名、格式化、折叠、大纲、语义着色、代码动作。\n"
                + "   任何 LSP 客户端（VS Code / Neovim / Zed / Emacs）都能接。\n"
                + "\n"
                + "3) HTTP API（给 CAD 插件 / Python / 网页这类“非 AI 客户端”）\n"
                + "   FreePressIde.exe --api 8737 [--token 口令]\n"
                + "   GET  /health  /tools  /skills  /openapi.json\n"
                + "   POST /tools/{name}  /chat  /skills/{name}/apply  /lsp/diagnostics  /dcl/render\n"
                + "   默认只监听 127.0.0.1；跨机访问必须加 --token（客户端带 X-Api-Token）。\n"
                + "\n"
                + "4) CLI（给脚本和 agent 用）\n"
                + "   FreePressIde.exe --cli check <工程|目录|文件> [--json]  全工程 LISP 检查（CI 用）\n"
                + "   FreePressIde.exe --cli format <文件> [--wide] [--write]\n"
                + "   FreePressIde.exe --cli outline <文件> [--json]\n"
                + "   FreePressIde.exe --cli eval \"(+ 1 2)\"\n"
                + "   FreePressIde.exe --cli dcl-parse <dcl> [--json]        解析 DCL，列瓦片与 key\n"
                + "   FreePressIde.exe --cli dcl-extract <lsp|目录> [--json] 提取 .lsp 内嵌的 DCL\n"
                + "   FreePressIde.exe --cli dcl-format <dcl> [--write]\n"
                + "   FreePressIde.exe --cli dcl-png <dcl> --out x.png [--scale 2]\n"
                + "   FreePressIde.exe --cli skill-list [关键词] [--json]     技能清单\n"
                + "   FreePressIde.exe --cli skill-show <技能>               技能全文\n"
                + "   FreePressIde.exe --cli skill-new <技能> --description ... [--body|--body-file] [--scope 工程|用户]\n"
                + "   FreePressIde.exe --cli skill-apply <技能> [--args ...] [--file ...]\n"
                + "   FreePressIde.exe --cli git-status [--json]             当前分支 + 变更清单\n"
                + "   FreePressIde.exe --cli git-diff <文件> [--staged]\n"
                + "   FreePressIde.exe --cli git-log [文件] [--count 20]\n"
                + "   FreePressIde.exe --cli git-stage <文件...> [--unstage]\n"
                + "   FreePressIde.exe --cli git-commit -m \"信息\" [--all]\n"
                + "   FreePressIde.exe --cli git-branch\n"
                + "   FreePressIde.exe --cli tools            列出所有工具与 schema\n"
                + "   FreePressIde.exe --cli call <工具> --json \"{...}\"\n"
                + "\n"
                + "工具分工：\n"
                + "  ide_*        文件读写 / 搜索 / LISP 检查格式化求值 / DCL 解析渲染 / 工程与构建\n"
                + "  ide_git_*    Git：状态、差异、日志、暂存、提交、分支、blame、文件历史、拉取推送\n"
                + "  ide_skill_*  技能：清单、查看、套用、新建、删除（工程级 > 用户级 > 内置）\n"
                + "  GuiOnly      带 (仅 IDE 界面内可用) 的工具在 MCP/CLI 下会返回说明而不是崩掉\n";
        }

        // ------------------------------------------------------------------
        // Git 小工具
        // ------------------------------------------------------------------

        /// <summary>把参数里的 path 解析成仓库根目录；不是仓库时给出可操作的错误说明。</summary>
        internal static string GitRoot(JsonElement args, out string error)
        {
            error = null;
            if (!GitService.Available)
            {
                error = "未找到 git.exe。安装 Git for Windows 或把 git 加入 PATH 后重试。";
                return null;
            }
            string path = IdeToolRegistry.ResolvePath(Str(args, "path", IdeToolRegistry.WorkspaceRoot));
            string root = GitService.FindRepository(path);
            if (root == null)
            {
                error = "这个路径不是 git 仓库: " + path + "（可以 ide_git_sync action=init 初始化）。";
            }
            return root;
        }

        /// <summary>git 的路径参数用仓库相对路径最稳（绝对路径在盘符不同的子模块里会出错）。</summary>
        internal static string RelPath(string root, string file)
        {
            if (string.IsNullOrEmpty(file))
            {
                return file;
            }
            string full = IdeToolRegistry.ResolvePath(file);
            try
            {
                string baseDir = Path.GetFullPath(root).TrimEnd('\\') + "\\";
                string resolved = Path.GetFullPath(full);
                if (resolved.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase))
                {
                    return resolved.Substring(baseDir.Length);
                }
            }
            catch
            {
                // 解析失败就用原样
            }
            return full;
        }

        internal static List<string> StrList(JsonElement args, string name, string root)
        {
            List<string> list = new List<string>();
            if (args.ValueKind != JsonValueKind.Object)
            {
                return list;
            }
            JsonElement value;
            if (!args.TryGetProperty(name, out value))
            {
                return list;
            }
            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        list.Add(RelPath(root, item.GetString()));
                    }
                }
            }
            else if (value.ValueKind == JsonValueKind.String)
            {
                list.Add(RelPath(root, value.GetString()));
            }
            return list;
        }

        /// <summary>把"工程目录 / .sln / 工程文件"统一解析成可编辑的工程文件；目录工程返回 null。</summary>
        internal static string ResolveProjectFile(string path)
        {
            path = IdeToolRegistry.ResolvePath(path);
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }
            try
            {
                if (Directory.Exists(path))
                {
                    string error;
                    IdeProjectInfo info = IdeProjectInfo.Detect(path, out error);
                    if (info != null && !string.IsNullOrEmpty(info.CsprojPath) && File.Exists(info.CsprojPath))
                    {
                        return info.CsprojPath;
                    }
                    return null;
                }
                if (path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase))
                {
                    string error;
                    IdeProjectInfo info = IdeProjectInfo.Detect(path, out error);
                    return info != null && !string.IsNullOrEmpty(info.CsprojPath) && File.Exists(info.CsprojPath)
                        ? info.CsprojPath
                        : null;
                }
                return ProjectFileEditor.IsSupported(path) ? path : null;
            }
            catch
            {
                return null;
            }
        }

        internal static void NotifyProjectChanged(string projectFile)
        {
            try
            {
                IdeToolRegistry.ProjectFilesChanged?.Invoke(projectFile);
            }
            catch
            {
            }
        }

        // ------------------------------------------------------------------
        // 小工具
        // ------------------------------------------------------------------

        internal static string Str(JsonElement args, string name, string fallback)
        {
            if (args.ValueKind != JsonValueKind.Object)
            {
                return fallback;
            }
            JsonElement value;
            if (!args.TryGetProperty(name, out value))
            {
                return fallback;
            }
            if (value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }
            if (value.ValueKind == JsonValueKind.Null || value.ValueKind == JsonValueKind.Undefined)
            {
                return fallback;
            }
            return value.ToString();
        }

        internal static int Int(JsonElement args, string name, int fallback)
        {
            string text = Str(args, name, null);
            int value;
            return text != null && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
                ? value : fallback;
        }

        internal static bool Bool(JsonElement args, string name, bool fallback)
        {
            string text = Str(args, name, null);
            if (text == null)
            {
                return fallback;
            }
            return string.Equals(text, "true", StringComparison.OrdinalIgnoreCase) || text == "1";
        }

        internal static string Trim(string text, int max)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }
            text = text.Replace("\r", " ").Replace("\n", " ");
            return text.Length <= max ? text : text.Substring(0, max) + "…";
        }

        internal static string ReadText(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            }
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch
            {
                // 不是合法 UTF-8：多半是 GBK 老文件，用系统 ANSI 兜底
                try
                {
                    return Encoding.GetEncoding(0).GetString(bytes);
                }
                catch
                {
                    return Encoding.UTF8.GetString(bytes);
                }
            }
        }

        internal static bool IsIgnored(string path)
        {
            string lower = path.ToLowerInvariant();
            return lower.Contains("\\bin\\") || lower.Contains("\\obj\\") || lower.Contains("\\.git\\")
                || lower.Contains("\\node_modules\\") || lower.Contains("\\.vs\\")
                || lower.Contains("\\.workbuddy\\") || lower.Contains("\\packages\\");
        }

        internal static bool IsTextFile(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            switch (ext)
            {
                case ".lsp":
                case ".lisp":
                case ".mnl":
                case ".dcl":
                case ".prj":
                case ".fplisp":
                case ".cs":
                case ".xaml":
                case ".xml":
                case ".json":
                case ".md":
                case ".txt":
                case ".ini":
                case ".csproj":
                case ".sln":
                case ".config":
                    return true;
                default:
                    return false;
            }
        }

        private static int CountTiles(DclTile tile)
        {
            if (tile == null)
            {
                return 0;
            }
            int count = 1;
            for (int i = 0; i < tile.Children.Count; i++)
            {
                count += CountTiles(tile.Children[i]);
            }
            return count;
        }

        private static List<string> KeysOf(DclTile dialog)
        {
            List<string> keys = new List<string>();
            CollectKeys(dialog, keys);
            return keys;
        }

        private static void CollectKeys(DclTile tile, List<string> keys)
        {
            if (!string.IsNullOrEmpty(tile.Key))
            {
                keys.Add(tile.Key);
            }
            for (int i = 0; i < tile.Children.Count; i++)
            {
                CollectKeys(tile.Children[i], keys);
            }
        }
    }
}
