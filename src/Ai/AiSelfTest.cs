using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace FreePressIde.Ai
{
    /// <summary>
    /// AI 接入层的无界面回归：工具 schema / 工具调用 / MCP 握手 / LSP 握手。
    /// 不联网、不依赖任何客户端 —— MCP 与 LSP 都用内存流跑一遍完整交互。
    /// </summary>
    public static class AiSelfTest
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
                    sb.AppendLine("       " + detail);
                }
            };

            try
            {
                // ---- 1) 工具目录 ----
                IList<IdeTool> tools = IdeToolRegistry.All;
                bool schemaOk = true;
                StringBuilder schemaErrors = new StringBuilder();
                foreach (IdeTool tool in tools)
                {
                    try
                    {
                        using (JsonDocument document = JsonDocument.Parse(tool.InputSchema))
                        {
                            if (document.RootElement.ValueKind != JsonValueKind.Object)
                            {
                                schemaOk = false;
                                schemaErrors.AppendLine("       · " + tool.Name + " schema 不是对象");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        schemaOk = false;
                        schemaErrors.AppendLine("       · " + tool.Name + ": " + ex.Message);
                    }
                }
                check(tools.Count >= 15 && schemaOk, "工具目录与 JSON Schema",
                    "工具 " + tools.Count + " 个" + (schemaOk ? "，schema 全部合法" : "，有非法 schema"));
                if (schemaErrors.Length > 0)
                {
                    sb.Append(schemaErrors);
                }

                string toolsJson = IdeToolRegistry.BuildToolsJson(false);
                bool listOk = false;
                int listCount = 0;
                try
                {
                    using (JsonDocument document = JsonDocument.Parse(toolsJson))
                    {
                        listCount = document.RootElement.GetArrayLength();
                        listOk = listCount == tools.Count;
                    }
                }
                catch (Exception ex)
                {
                    sb.AppendLine("       tools/list JSON 非法: " + ex.Message);
                }
                check(listOk, "MCP tools/list JSON", "条目 " + listCount + " / 工具 " + tools.Count);

                string openAiJson = IdeToolRegistry.BuildToolsJson(true);
                bool openAiOk = false;
                try
                {
                    using (JsonDocument document = JsonDocument.Parse(openAiJson))
                    {
                        openAiOk = document.RootElement[0].GetProperty("type").GetString() == "function";
                    }
                }
                catch (Exception ex)
                {
                    sb.AppendLine("       OpenAI tools JSON 非法: " + ex.Message);
                }
                check(openAiOk, "OpenAI 函数调用 schema", "首项 type=function");

                // ---- 2) 直接调用工具 ----
                check(Invoke("ide_ping", "{}").IndexOf("FreePress", StringComparison.Ordinal) >= 0,
                    "ide_ping", Trim(Invoke("ide_ping", "{}"), 90));

                string dcl = Dcl.DclTileTypes.DemoSource();
                string parseJson = Invoke("ide_dcl_parse", "{\"text\":" + JsonSerializer.Serialize(dcl) + "}");
                bool parseOk = parseJson.IndexOf("sample_dialog", StringComparison.Ordinal) >= 0
                    && parseJson.IndexOf("\"keys\"", StringComparison.Ordinal) >= 0;
                check(parseOk, "ide_dcl_parse", parseOk ? "识别到 sample_dialog 与 key 清单" : Trim(parseJson, 160));

                string pngPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "freepress_aitest_dcl.png");
                try
                {
                    if (File.Exists(pngPath))
                    {
                        File.Delete(pngPath);
                    }
                }
                catch
                {
                }
                string renderOut = Invoke("ide_dcl_render",
                    "{\"text\":" + JsonSerializer.Serialize(dcl) + ",\"outPath\":" + JsonSerializer.Serialize(pngPath) + "}");
                bool renderOk = File.Exists(pngPath) && new FileInfo(pngPath).Length > 2000;
                check(renderOk, "ide_dcl_render（MCP 场景下离屏渲染）",
                    File.Exists(pngPath) ? new FileInfo(pngPath).Length + " 字节 · " + Trim(renderOut, 60) : Trim(renderOut, 160));

                string circles = @"D:\FreePress\APP\Free_Circles.lsp";
                if (File.Exists(circles))
                {
                    string extract = Invoke("ide_dcl_extract", "{\"path\":" + JsonSerializer.Serialize(circles) + "}");
                    check(extract.IndexOf("free_circles_dialog", StringComparison.Ordinal) >= 0,
                        "ide_dcl_extract", Trim(extract, 120));
                }

                string broken = Invoke("ide_lisp_check", "{\"text\":\"(defun foo (a) (princ a)\"}");
                bool brokenOk = broken.IndexOf("\"errors\": 1", StringComparison.Ordinal) >= 0
                    || broken.IndexOf("\"errors\": 2", StringComparison.Ordinal) >= 0
                    || broken.IndexOf("\"errors\": 3", StringComparison.Ordinal) >= 0;
                check(brokenOk, "ide_lisp_check（缺右括号应报错）", Trim(broken, 200));

                string clean = Invoke("ide_lisp_check", "{\"text\":\"(defun foo (a) (+ a 1))\"}");
                check(clean.IndexOf("\"errors\": 0", StringComparison.Ordinal) >= 0,
                    "ide_lisp_check（合法代码无错）", Trim(clean, 160));

                string messy = "(defun foo (a b)\n(if (> a b)\n(princ a)\n(princ b)))\n";
                string formatted = Invoke("ide_lisp_format",
                    "{\"text\":" + JsonSerializer.Serialize(messy) + ",\"style\":\"narrow\"}");
                bool formatOk = formatted.IndexOf("\n  (if", StringComparison.Ordinal) >= 0
                    && formatted.IndexOf("\n    (princ a)", StringComparison.Ordinal) >= 0;
                check(formatOk, "ide_lisp_format（缩进归位）", Trim(formatted.Replace("\n", " ⏎ "), 160));

                string eval = Invoke("ide_lisp_eval", "{\"code\":\"(+ 1 2)\"}");
                check(eval.Trim() == "3", "ide_lisp_eval", "(+ 1 2) → " + Trim(eval, 40));

                string docs = Invoke("ide_lisp_docs", "{\"symbol\":\"strcat\"}");
                check(docs.IndexOf("strcat", StringComparison.Ordinal) >= 0, "ide_lisp_docs",
                    Trim(docs.Replace("\n", " | "), 140));

                string project = Invoke("ide_project_info", "{\"path\":" + JsonSerializer.Serialize(IdeToolRegistry.WorkspaceRoot) + "}");
                check(project.IndexOf("\"kind\"", StringComparison.Ordinal) >= 0, "ide_project_info", Trim(project, 160));

                // ---- 3) MCP 握手（内存流） ----
                try
                {
                    string requests =
                        "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\",\"clientInfo\":{\"name\":\"aitest\"}}}\n"
                        + "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n"
                        + "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}\n"
                        + "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"ide_ping\",\"arguments\":{}}}\n"
                        + "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"resources/list\"}\n";
                    using (MemoryStream input = new MemoryStream(Encoding.UTF8.GetBytes(requests)))
                    using (MemoryStream outputStream = new MemoryStream())
                    using (StreamWriter writer = new StreamWriter(outputStream, new UTF8Encoding(false)) { AutoFlush = true })
                    {
                        McpServer.Run(IdeToolRegistry.WorkspaceRoot, input, writer);
                        writer.Flush();
                        string output = Encoding.UTF8.GetString(outputStream.ToArray());
                        string[] lines = output.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        bool initOk = lines.Length >= 4 && lines[0].IndexOf("serverInfo", StringComparison.Ordinal) > 0;
                        bool toolsOk = lines.Length >= 4 && lines[1].IndexOf("\"tools\"", StringComparison.Ordinal) > 0;
                        bool callOk = lines.Length >= 4 && lines[2].IndexOf("\"content\"", StringComparison.Ordinal) > 0;
                        bool resOk = lines.Length >= 4 && lines[3].IndexOf("\"resources\"", StringComparison.Ordinal) > 0;
                        check(initOk && toolsOk && callOk && resOk, "MCP 握手（initialize/tools/resources）",
                            "响应 " + lines.Length + " 条：" + (initOk ? "init✓ " : "init✗ ")
                            + (toolsOk ? "tools✓ " : "tools✗ ") + (callOk ? "call✓ " : "call✗ ")
                            + (resOk ? "resources✓" : "resources✗"));
                        if (!(initOk && toolsOk && callOk && resOk))
                        {
                            sb.AppendLine("       " + Trim(output, 600));
                        }
                    }
                }
                catch (Exception ex)
                {
                    check(false, "MCP 握手", ex.Message);
                }

                // ---- 3b) MCP prompts = 技能（客户端里点一下就带上下文发过来） ----
                try
                {
                    string requests =
                        "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"clientInfo\":{\"name\":\"aitest\"}}}\n"
                        + "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"prompts/list\"}\n"
                        + "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"prompts/get\",\"params\":{\"name\":\"autolisp-review\",\"arguments\":{\"args\":\"只看作用域\"}}}\n"
                        + "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"prompts/get\",\"params\":{\"name\":\"不存在的技能\"}}\n";
                    using (MemoryStream input = new MemoryStream(Encoding.UTF8.GetBytes(requests)))
                    using (MemoryStream outputStream = new MemoryStream())
                    using (StreamWriter writer = new StreamWriter(outputStream, new UTF8Encoding(false)) { AutoFlush = true })
                    {
                        McpServer.Run(IdeToolRegistry.WorkspaceRoot, input, writer);
                        writer.Flush();
                        string output = Encoding.UTF8.GetString(outputStream.ToArray());
                        string initFrame = FrameById(output, 1);
                        string listFrame = FrameById(output, 2);
                        string getFrame = FrameById(output, 3);
                        string missFrame = FrameById(output, 4);
                        bool capOk = initFrame != null && initFrame.IndexOf("\"prompts\"", StringComparison.Ordinal) > 0;
                        // list 里必须同时有内置技能与描述，否则客户端只看到一个空列表
                        bool promptListOk = listFrame != null
                            && listFrame.IndexOf("autolisp-review", StringComparison.Ordinal) > 0
                            && listFrame.IndexOf("git-commit-message", StringComparison.Ordinal) > 0
                            && listFrame.IndexOf("\"arguments\"", StringComparison.Ordinal) > 0;
                        bool getOk = getFrame != null
                            && getFrame.IndexOf("\"role\":\"user\"", StringComparison.Ordinal) > 0
                            && getFrame.IndexOf("只看作用域", StringComparison.Ordinal) > 0
                            && getFrame.IndexOf("技能", StringComparison.Ordinal) > 0;
                        bool missOk = missFrame != null && missFrame.IndexOf("没有这个技能", StringComparison.Ordinal) > 0;
                        check(capOk && promptListOk && getOk && missOk, "MCP prompts（技能→prompts/list/get）",
                            "技能数 " + SkillLibrary.All().Count
                            + "：" + (capOk ? "caps✓ " : "caps✗ ") + (promptListOk ? "list✓ " : "list✗ ")
                            + (getOk ? "get✓ " : "get✗ ") + (missOk ? "miss✓" : "miss✗"));
                        if (!(capOk && promptListOk && getOk && missOk))
                        {
                            sb.AppendLine("       " + Trim(output, 900));
                        }
                    }
                }
                catch (Exception ex)
                {
                    check(false, "MCP prompts", ex.Message);
                }

                // ---- 3c) 技能库：内置 → 复制成工程级 → 覆盖生效 → 删除 ----
                try
                {
                    IList<Skill> builtIn = SkillLibrary.BuiltIns();
                    bool parseBuiltInOk = builtIn.Count >= 5
                        && builtIn.All(s => s.Name.Length > 0 && s.Description.Length > 0 && s.Body.Length > 0);
                    check(parseBuiltInOk, "技能库（内置技能解析）",
                        builtIn.Count + " 个：" + string.Join(", ", builtIn.Select(s => s.Name).Take(5)));

                    string name = "aitest-temp-skill";
                    string created = Invoke("ide_skill_new", "{\"name\":\"" + name + "\",\"scope\":\"用户\","
                        + "\"description\":\"自测技能\",\"body\":\"第一行\"}");
                    bool createOk = created.IndexOf("已创建", StringComparison.Ordinal) >= 0;
                    Skill found = SkillLibrary.Find(name);
                    bool findOk = found != null && found.Scope == "用户" && found.Body.Contains("第一行");
                    string applied = Invoke("ide_skill_apply", "{\"name\":\"" + name + "\",\"args\":\"跑一下\",\"file\":\"D:\\\\FreePress\\\\APP\\\\Free_CMDX.lsp\"}");
                    bool applyOk = applied.IndexOf("【技能】", StringComparison.Ordinal) >= 0
                        && applied.IndexOf("【本次要求】跑一下", StringComparison.Ordinal) >= 0
                        && applied.IndexOf("AutoLISP", StringComparison.Ordinal) >= 0;
                    string deleted = Invoke("ide_skill_delete", "{\"name\":\"" + name + "\"}");
                    bool deleteOk = deleted.IndexOf("已删除", StringComparison.Ordinal) >= 0
                        && SkillLibrary.Find(name) == null;
                    check(createOk && findOk && applyOk && deleteOk,
                        "技能库（创建/发现/套用/删除）",
                        (createOk ? "create✓ " : "create✗ ") + (findOk ? "find✓ " : "find✗ ")
                        + (applyOk ? "apply✓ " : "apply✗ ") + (deleteOk ? "delete✓" : "delete✗"));
                    if (!(createOk && findOk && applyOk && deleteOk))
                    {
                        sb.AppendLine("       " + Trim(created + " | " + applied + " | " + deleted, 600));
                    }
                }
                catch (Exception ex)
                {
                    check(false, "技能库", ex.Message);
                }

                // ---- 4) LSP 握手（内存流） ----
                try
                {
                    string lispText =
                        "(defun c:hello ( / s)\n" +
                        "  (setq s \"hi\")\n" +
                        "  (princ s)\n" +
                        "  (princ)\n" +
                        ")\n";
                    string uri = "file:///D:/FreePress/APP/__lsp_probe.lsp";
                    List<string> payloads = new List<string>
                    {
                        "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"processId\":null,\"rootUri\":\"file:///D:/FreePress/APP\",\"capabilities\":{}}}",
                        "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}",
                        "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"autolisp\",\"version\":1,\"text\":" + JsonSerializer.Serialize(lispText) + "}}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"textDocument/documentSymbol\",\"params\":{\"textDocument\":{\"uri\":\"" + uri + "\"}}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"textDocument/completion\",\"params\":{\"textDocument\":{\"uri\":\"" + uri + "\"},\"position\":{\"line\":1,\"character\":10}}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"textDocument/foldingRange\",\"params\":{\"textDocument\":{\"uri\":\"" + uri + "\"}}}"
                    };
                    StringBuilder frame = new StringBuilder();
                    foreach (string payload in payloads)
                    {
                        frame.Append("Content-Length: ").Append(Encoding.UTF8.GetByteCount(payload)).Append("\r\n\r\n").Append(payload);
                    }
                    using (MemoryStream input = new MemoryStream(Encoding.UTF8.GetBytes(frame.ToString())))
                    using (MemoryStream outputStream = new MemoryStream())
                    using (StreamWriter writer = new StreamWriter(outputStream, new UTF8Encoding(false)) { AutoFlush = true })
                    {
                        LspServer.Run(@"D:\FreePress\APP", input, writer);
                        writer.Flush();
                        string output = Encoding.UTF8.GetString(outputStream.ToArray());
                        int messages = CountOccurrences(output, "Content-Length:");
                        bool capOk = output.IndexOf("completionProvider", StringComparison.Ordinal) > 0;
                        bool diagOk = output.IndexOf("publishDiagnostics", StringComparison.Ordinal) > 0;
                        bool symbolOk = output.IndexOf("\"c:hello\"", StringComparison.Ordinal) > 0;
                        bool completionOk = output.IndexOf("\"items\"", StringComparison.Ordinal) > 0;
                        bool foldingOk = output.IndexOf("foldingRange", StringComparison.Ordinal) > 0
                            || output.IndexOf("\"startLine\"", StringComparison.Ordinal) > 0;
                        check(capOk && diagOk && symbolOk && completionOk,
                            "LSP 握手（initialize/diagnostics/symbol/completion）",
                            "帧 " + messages + " 条：" + (capOk ? "caps✓ " : "caps✗ ")
                            + (diagOk ? "diag✓ " : "diag✗ ") + (symbolOk ? "symbol✓ " : "symbol✗ ")
                            + (completionOk ? "completion✓ " : "completion✗ ")
                            + (foldingOk ? "folding✓" : "folding✗"));
                        if (!(capOk && diagOk && symbolOk && completionOk))
                        {
                            sb.AppendLine("       " + Trim(output, 800));
                        }
                    }
                }
                catch (Exception ex)
                {
                    check(false, "LSP 握手", ex.Message);
                }

                // ---- 5) LSP 语义方法（hover / 跳定义 / 引用 / 重命名 / 签名 / 格式化 / 工作区符号） ----
                // 这一段是给"编辑体验"兜底的：只有补全和大纲能用不算语言服务器，
                // 所以把 VS Code AutoLISP 扩展用到的那批方法全部真跑一遍。
                try
                {
                    string text =
                        "(defun my-add (a b)\n" +
                        "  (+ a b)\n" +
                        ")\n" +
                        "(defun c:hello ( / s)\n" +
                        "  (setq s \"hi\")\n" +
                        "  (princ (strcat \"x\" \"y\"))\n" +
                        "  (princ (my-add 1 2))\n" +
                        "  (princ)\n" +
                        ")\n";
                    string uri = "file:///D:/FreePress/APP/__lsp_semantic.lsp";
                    // (strcat "x" 之后：第 5 行（0 基）第 17 列，位于字符串前的参数位置
                    string posStrCat = "{\"line\":5,\"character\":17}";
                    // my-add 调用处：第 6 行第 15 列
                    string posCall = "{\"line\":6,\"character\":15}";
                    // my-add 定义处：第 0 行第 7 列
                    string posDef = "{\"line\":0,\"character\":7}";
                    string docRef = "\"textDocument\":{\"uri\":\"" + uri + "\"}";
                    List<string> payloads = new List<string>
                    {
                        "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"processId\":null,\"rootUri\":\"file:///D:/FreePress/APP\",\"capabilities\":{}}}",
                        "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}",
                        "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"autolisp\",\"version\":1,\"text\":" + JsonSerializer.Serialize(text) + "}}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"textDocument/hover\",\"params\":{" + docRef + ",\"position\":" + posCall + "}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"textDocument/definition\",\"params\":{" + docRef + ",\"position\":" + posCall + "}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"textDocument/references\",\"params\":{" + docRef + ",\"position\":" + posDef + ",\"context\":{\"includeDeclaration\":true}}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"textDocument/prepareRename\",\"params\":{" + docRef + ",\"position\":" + posDef + "}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"textDocument/rename\",\"params\":{" + docRef + ",\"position\":" + posDef + ",\"newName\":\"my-sum\"}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"textDocument/signatureHelp\",\"params\":{" + docRef + ",\"position\":" + posStrCat + "}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"textDocument/formatting\",\"params\":{" + docRef + ",\"options\":{\"tabSize\":2,\"insertSpaces\":true}}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"workspace/symbol\",\"params\":{\"query\":\"my-add\"}}"
                    };
                    string output = RunLsp(payloads, @"D:\FreePress\APP");
                    // 逐条响应单独抠出来判断：整段里出现 uri 不能证明该方法有结果
                    // （之前 definition 返回 [] 时，诊断帧里的 uri 会把断言骗过去）。
                    string hoverFrame = FrameById(output, 2);
                    string defFrame = FrameById(output, 3);
                    string refFrame = FrameById(output, 4);
                    string preRenameFrame = FrameById(output, 5);
                    string renameFrame = FrameById(output, 6);
                    string fmtFrame = FrameById(output, 8);
                    string wsSymFrame = FrameById(output, 9);
                    bool hoverOk = hoverFrame != null && hoverFrame.IndexOf("\"contents\"", StringComparison.Ordinal) > 0;
                    bool defOk = defFrame != null
                        && defFrame.IndexOf("__lsp_semantic.lsp", StringComparison.Ordinal) > 0
                        && defFrame.IndexOf("\"range\"", StringComparison.Ordinal) > 0;
                    bool refsOk = refFrame != null && refFrame.IndexOf("__lsp_semantic.lsp", StringComparison.Ordinal) > 0;
                    bool preRenameOk = preRenameFrame != null
                        && preRenameFrame.IndexOf("\"placeholder\":\"my-add\"", StringComparison.Ordinal) > 0;
                    bool renameOk = renameFrame != null && renameFrame.IndexOf("my-sum", StringComparison.Ordinal) > 0;
                    bool signOk = output.IndexOf("\"signatures\"", StringComparison.Ordinal) > 0;
                    bool fmtEditOk = fmtFrame != null && fmtFrame.IndexOf("\"newText\"", StringComparison.Ordinal) > 0;
                    bool wsSymOk = wsSymFrame != null && wsSymFrame.IndexOf("\"my-add\"", StringComparison.Ordinal) > 0;
                    check(hoverOk && defOk && refsOk && preRenameOk && renameOk && signOk && fmtEditOk && wsSymOk,
                        "LSP 语义（hover/definition/references/rename/signature/format/workspaceSymbol）",
                        (hoverOk ? "hover✓ " : "hover✗ ") + (defOk ? "def✓ " : "def✗ ")
                        + (refsOk ? "refs✓ " : "refs✗ ") + (preRenameOk ? "prepare✓ " : "prepare✗ ")
                        + (renameOk ? "rename✓ " : "rename✗ ")
                        + (signOk ? "signature✓ " : "signature✗ ")
                        + (fmtEditOk ? "format✓ " : "format✗ ")
                        + (wsSymOk ? "wsSymbol✓" : "wsSymbol✗"));
                    if (!(hoverOk && defOk && refsOk && preRenameOk && renameOk && signOk && fmtEditOk && wsSymOk))
                    {
                        sb.AppendLine("       " + Trim(output, 1200));
                    }

                    // 签名帮助必须带出 strcat 的真实签名，而不是 null
                    string sigFrame = ExtractFrame(output, "\"signatures\"");
                    check(sigFrame != null && sigFrame.IndexOf("strcat", StringComparison.OrdinalIgnoreCase) >= 0,
                        "LSP 签名帮助命中 strcat",
                        sigFrame == null ? "未找到 signatures 帧" : Trim(sigFrame, 260));
                }
                catch (Exception ex)
                {
                    check(false, "LSP 语义方法", ex.Message);
                }

                // ---- 5d) LSP 语义着色 + 代码动作（Alt+Enter 那一套） ----
                try
                {
                    // 故意写成：缺一个右括号、调用了未定义函数、defun 里有 setvar 却没有 *error*
                    string text =
                        "(defun c:probe ( / s)\n" +
                        "  (setvar \"OSMODE\" 0)\n" +
                        "  (setq s (strcat \"a\" \"b\"))\n" +
                        "  (my-missing-helper s)\n" +
                        "  (princ s)\n";
                    string uri = "file:///D:/FreePress/APP/__lsp_fix.lsp";
                    string docRef = "\"textDocument\":{\"uri\":\"" + uri + "\"}";
                    List<string> payloads = new List<string>
                    {
                        "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"rootUri\":\"file:///D:/FreePress/APP\",\"capabilities\":{}}}",
                        "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}",
                        "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"autolisp\",\"version\":1,\"text\":" + JsonSerializer.Serialize(text) + "}}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"textDocument/semanticTokens/full\",\"params\":{" + docRef + "}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"textDocument/codeAction\",\"params\":{" + docRef + ",\"range\":{\"start\":{\"line\":2,\"character\":3},\"end\":{\"line\":2,\"character\":3}},\"context\":{\"diagnostics\":[]}}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"textDocument/codeAction\",\"params\":{" + docRef + ",\"range\":{\"start\":{\"line\":3,\"character\":8},\"end\":{\"line\":3,\"character\":8}},\"context\":{\"diagnostics\":[]}}}"
                    };
                    string output = RunLsp(payloads, @"D:\FreePress\APP");
                    string initFrame = FrameById(output, 1);
                    string tokenFrame = FrameById(output, 2);
                    string fixFrame = FrameById(output, 3);
                    string stubFrame = FrameById(output, 4);
                    bool legendOk = initFrame != null
                        && initFrame.IndexOf("semanticTokensProvider", StringComparison.Ordinal) > 0
                        && initFrame.IndexOf("codeActionProvider", StringComparison.Ordinal) > 0;
                    // data 必须是 5 的倍数（deltaLine/deltaChar/length/type/modifiers）
                    int tokenCount = tokenFrame == null ? 0 : CountNumbersBeforeBracket(tokenFrame, "\"data\":[");
                    bool tokensOk = tokenCount >= 10 && tokenCount % 5 == 0;
                    bool bracketFixOk = fixFrame != null && fixFrame.IndexOf("补齐", StringComparison.Ordinal) > 0;
                    bool guardFixOk = fixFrame != null && fixFrame.IndexOf("*error*", StringComparison.Ordinal) > 0;
                    bool stubOk = stubFrame != null
                        && stubFrame.IndexOf("my-missing-helper", StringComparison.Ordinal) > 0
                        && stubFrame.IndexOf("defun", StringComparison.Ordinal) > 0;
                    check(legendOk && tokensOk && bracketFixOk && guardFixOk && stubOk,
                        "LSP 语义着色 + 代码动作（补括号/加 *error*/生成存根）",
                        (legendOk ? "legend✓ " : "legend✗ ")
                        + (tokensOk ? "tokens=" + tokenCount / 5 + "✓ " : "tokens✗ ")
                        + (bracketFixOk ? "bracket✓ " : "bracket✗ ")
                        + (guardFixOk ? "errorGuard✓ " : "errorGuard✗ ")
                        + (stubOk ? "stub✓" : "stub✗"));
                    if (!(legendOk && tokensOk && bracketFixOk && guardFixOk && stubOk))
                    {
                        sb.AppendLine("       " + Trim(output, 1400));
                    }
                }
                catch (Exception ex)
                {
                    check(false, "LSP 语义着色 + 代码动作", ex.Message);
                }

                // ---- 6) LSP 处理 DCL 文档（大纲 / 折叠 / 诊断 / 格式化） ----
                try
                {
                    string dclText = "sample : dialog { label = \"演示\";\n  : column {\n    : edit_box { key = \"name\"; }\n  }\n}\n";
                    string uri = "file:///D:/FreePress/APP/__lsp_probe.dcl";
                    string docRef = "\"textDocument\":{\"uri\":\"" + uri + "\"}";
                    List<string> payloads = new List<string>
                    {
                        "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"processId\":null,\"rootUri\":\"file:///D:/FreePress/APP\",\"capabilities\":{}}}",
                        "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}",
                        "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{\"textDocument\":{\"uri\":\"" + uri + "\",\"languageId\":\"dcl\",\"version\":1,\"text\":" + JsonSerializer.Serialize(dclText) + "}}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"textDocument/documentSymbol\",\"params\":{" + docRef + "}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"textDocument/foldingRange\",\"params\":{" + docRef + "}}",
                        "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"textDocument/completion\",\"params\":{" + docRef + ",\"position\":{\"line\":1,\"character\":4}}}"
                    };
                    string output = RunLsp(payloads, @"D:\FreePress\APP");
                    bool symOk = output.IndexOf("\"sample\"", StringComparison.Ordinal) > 0;
                    bool foldOk = output.IndexOf("\"startLine\"", StringComparison.Ordinal) > 0;
                    bool compOk = output.IndexOf("\"items\"", StringComparison.Ordinal) > 0;
                    check(symOk && foldOk && compOk, "LSP 处理 DCL 文档（大纲/折叠/补全）",
                        (symOk ? "symbol✓ " : "symbol✗ ") + (foldOk ? "fold✓ " : "fold✗ ")
                        + (compOk ? "completion✓" : "completion✗"));
                    if (!(symOk && foldOk && compOk))
                    {
                        sb.AppendLine("       " + Trim(output, 900));
                    }
                }
                catch (Exception ex)
                {
                    check(false, "LSP 处理 DCL 文档", ex.Message);
                }
            }
            catch (Exception ex)
            {
                failed++;
                sb.AppendLine("[FAIL] 异常: " + ex);
            }

            sb.AppendLine(failed == 0 ? "AITEST: ALL PASSED" : "AITEST: " + failed + " FAILED");
            File.WriteAllText(logPath, sb.ToString(), new UTF8Encoding(false));
            return failed;
        }

        private static string Invoke(string tool, string argsJson)
        {
            using (JsonDocument document = JsonDocument.Parse(argsJson))
            {
                IdeToolResult result = IdeToolRegistry.Invoke(tool, document.RootElement);
                return (result.IsError ? "[ERROR] " : string.Empty) + result.Text;
            }
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }

        /// <summary>把一串 LSP 请求放进内存流跑一遍，返回完整输出（含 Content-Length 帧头）。</summary>
        private static string RunLsp(IList<string> payloads, string root)
        {
            StringBuilder frame = new StringBuilder();
            foreach (string payload in payloads)
            {
                frame.Append("Content-Length: ").Append(Encoding.UTF8.GetByteCount(payload))
                     .Append("\r\n\r\n").Append(payload);
            }
            using (MemoryStream input = new MemoryStream(Encoding.UTF8.GetBytes(frame.ToString())))
            using (MemoryStream outputStream = new MemoryStream())
            using (StreamWriter writer = new StreamWriter(outputStream, new UTF8Encoding(false)) { AutoFlush = true })
            {
                LspServer.Run(root, input, writer);
                writer.Flush();
                return Encoding.UTF8.GetString(outputStream.ToArray());
            }
        }

        /// <summary>从整段输出里抠出包含指定标记的那一帧（用于细看某条响应）。</summary>
        private static string ExtractFrame(string output, string marker)
        {
            int hit = output.IndexOf(marker, StringComparison.Ordinal);
            if (hit < 0)
            {
                return null;
            }
            int start = output.LastIndexOf("Content-Length:", hit, StringComparison.Ordinal);
            int end = output.IndexOf("Content-Length:", hit, StringComparison.Ordinal);
            if (start < 0)
            {
                start = 0;
            }
            return end < 0 ? output.Substring(start) : output.Substring(start, end - start);
        }

        /// <summary>按 LSP 响应 id 取出整帧；"id":2 不会误匹配 "id":20。</summary>
        private static string FrameById(string output, int id)
        {
            string needle = "\"id\":" + id + ",";
            string needle2 = "\"id\":" + id + "}";
            int hit = output.IndexOf(needle, StringComparison.Ordinal);
            if (hit < 0)
            {
                hit = output.IndexOf(needle2, StringComparison.Ordinal);
            }
            if (hit < 0)
            {
                return null;
            }
            int start = output.LastIndexOf("Content-Length:", hit, StringComparison.Ordinal);
            int end = output.IndexOf("Content-Length:", hit, StringComparison.Ordinal);
            if (start < 0)
            {
                start = 0;
            }
            return end < 0 ? output.Substring(start) : output.Substring(start, end - start);
        }

        /// <summary>数一下某个数组前缀后面有多少个数字（判断 semanticTokens 的 data 长度）。</summary>
        private static int CountNumbersBeforeBracket(string text, string marker)
        {
            int start = text.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
            {
                return 0;
            }
            start += marker.Length;
            int end = text.IndexOf(']', start);
            if (end < 0)
            {
                return 0;
            }
            string inner = text.Substring(start, end - start);
            int count = 0;
            foreach (string piece in inner.Split(','))
            {
                int ignored;
                if (int.TryParse(piece.Trim(), out ignored))
                {
                    count++;
                }
            }
            return count;
        }

        private static string Trim(string text, int max)
        {
            return IdeTools.Trim(text, max);
        }
    }
}
