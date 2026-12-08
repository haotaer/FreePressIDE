using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using FreePress.Debugger.Core;
using FreePressIde.Dcl;
using FreePressIde.Lisp;
using FreePressIde.Project;

namespace FreePressIde.Ai
{
    /// <summary>
    /// AutoLISP / DCL 的语言服务器（stdio + Content-Length 帧，LSP 3.17）。
    ///
    /// 有这层之后，VS Code / Neovim / Zed 里都能拿到和本 IDE 一样的体验：
    /// 补全、悬停文档、跳定义、查引用、重命名、格式化、折叠、大纲、实时语法诊断。
    /// DCL 文档也支持大纲/折叠/格式化/诊断（走 DclParser）。
    /// </summary>
    public static class LspServer
    {
        private const string ServerName = "freepress-autolisp";
        private const string ServerVersion = "1.0.0";

        private sealed class Doc
        {
            public string Uri;
            public string Path;
            public string Text = string.Empty;
            public string LanguageId = "autolisp";
            public int Version;
        }

        private static Stream _input;
        private static StreamWriter _output;
        private static readonly Dictionary<string, Doc> _docs = new Dictionary<string, Doc>(StringComparer.OrdinalIgnoreCase);
        private static LispWorkspaceIndex _index = new LispWorkspaceIndex();
        private static string _rootPath;
        private static bool _shutdownRequested;

        private static readonly JsonWriterOptions WriterOptions = new JsonWriterOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static int Run(string workspaceRoot)
        {
            return Run(workspaceRoot, null, null);
        }

        /// <summary>可注入输入输出流，便于回归测试（正常运行时传 null 用标准流）。</summary>
        public static int Run(string workspaceRoot, Stream input, StreamWriter output)
        {
            _input = input ?? Console.OpenStandardInput();
            _output = output ?? new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            if (!string.IsNullOrEmpty(workspaceRoot))
            {
                _rootPath = workspaceRoot;
            }
            Log("LSP 服务器启动，根目录=" + (_rootPath ?? "(未指定)"));

            while (true)
            {
                string payload = ReadMessage();
                if (payload == null)
                {
                    break;
                }
                if (payload.Trim().Length == 0)
                {
                    continue;
                }
                try
                {
                    using (JsonDocument document = JsonDocument.Parse(payload))
                    {
                        JsonElement root = document.RootElement;
                        if (root.ValueKind == JsonValueKind.Array)
                        {
                            foreach (JsonElement item in root.EnumerateArray())
                            {
                                Handle(item);
                            }
                        }
                        else
                        {
                            Handle(root);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log("消息处理失败: " + ex);
                }
                if (_shutdownRequested)
                {
                    // shutdown 之后的 exit 通知会让循环读到 EOF；这里继续读，直到客户端断开
                }
            }
            return 0;
        }

        // ------------------------------------------------------------------
        // 分发
        // ------------------------------------------------------------------

        private static void Handle(JsonElement message)
        {
            if (message.ValueKind != JsonValueKind.Object)
            {
                return;
            }
            string method = null;
            JsonElement id = default(JsonElement);
            bool hasId = false;
            JsonElement parameters = default(JsonElement);
            bool hasParams = false;
            JsonElement value;

            if (message.TryGetProperty("method", out value) && value.ValueKind == JsonValueKind.String)
            {
                method = value.GetString();
            }
            if (message.TryGetProperty("id", out value))
            {
                id = value;
                hasId = true;
            }
            if (message.TryGetProperty("params", out value))
            {
                parameters = value;
                hasParams = true;
            }
            if (string.IsNullOrEmpty(method))
            {
                return;
            }

            try
            {
                switch (method)
                {
                    case "initialize":
                        WriteResult(id, Initialize(hasParams ? parameters : default(JsonElement)));
                        return;
                    case "initialized":
                        return;
                    case "shutdown":
                        _shutdownRequested = true;
                        WriteResult(id, "null");
                        return;
                    case "exit":
                        Environment.Exit(0);
                        return;

                    case "textDocument/didOpen":
                        DidOpen(parameters);
                        return;
                    case "textDocument/didChange":
                        DidChange(parameters);
                        return;
                    case "textDocument/didClose":
                        DidClose(parameters);
                        return;
                    case "textDocument/didSave":
                        DidSave(parameters);
                        return;

                    case "textDocument/completion":
                        WriteResult(id, Completion(parameters));
                        return;
                    case "textDocument/hover":
                        WriteResult(id, Hover(parameters));
                        return;
                    case "textDocument/documentSymbol":
                        WriteResult(id, DocumentSymbols(parameters));
                        return;
                    case "textDocument/formatting":
                        WriteResult(id, Format(parameters, false));
                        return;
                    case "textDocument/rangeFormatting":
                        WriteResult(id, Format(parameters, true));
                        return;
                    case "textDocument/foldingRange":
                        WriteResult(id, FoldingRanges(parameters));
                        return;
                    case "textDocument/definition":
                        WriteResult(id, Definition(parameters));
                        return;
                    case "textDocument/references":
                        WriteResult(id, References(parameters));
                        return;
                    case "textDocument/prepareRename":
                        WriteResult(id, PrepareRename(parameters));
                        return;
                    case "textDocument/rename":
                        WriteResult(id, Rename(parameters));
                        return;
                    case "textDocument/signatureHelp":
                        WriteResult(id, SignatureHelp(parameters));
                        return;
                    case "workspace/symbol":
                        WriteResult(id, WorkspaceSymbols(parameters));
                        return;
                    case "textDocument/semanticTokens/full":
                        WriteResult(id, SemanticTokens(parameters));
                        return;
                    case "textDocument/codeAction":
                        WriteResult(id, CodeActions(parameters));
                        return;

                    case "$/cancelRequest":
                    case "workspace/didChangeConfiguration":
                    case "workspace/didChangeWatchedFiles":
                        return;

                    default:
                        if (hasId)
                        {
                            WriteError(id, -32601, "未实现的方法: " + method);
                        }
                        return;
                }
            }
            catch (Exception ex)
            {
                Log(method + " 失败: " + ex);
                if (hasId)
                {
                    WriteError(id, -32603, ex.Message);
                }
            }
        }

        private static string Initialize(JsonElement parameters)
        {
            if (parameters.ValueKind == JsonValueKind.Object)
            {
                JsonElement value;
                if (parameters.TryGetProperty("rootUri", out value) && value.ValueKind == JsonValueKind.String)
                {
                    _rootPath = PathFromUri(value.GetString());
                }
                else if (parameters.TryGetProperty("rootPath", out value) && value.ValueKind == JsonValueKind.String)
                {
                    _rootPath = value.GetString();
                }
            }
            if (string.IsNullOrEmpty(_rootPath))
            {
                _rootPath = IdeToolRegistry.WorkspaceRoot;
            }
            BuildIndex(_rootPath);

            return "{\"capabilities\":{"
                + "\"textDocumentSync\":{\"openClose\":true,\"change\":1,\"save\":{\"includeText\":false}},"
                + "\"completionProvider\":{\"triggerCharacters\":[\"(\",\" \",\"-\",\"_\"],\"resolveProvider\":false},"
                + "\"hoverProvider\":true,"
                + "\"documentSymbolProvider\":true,"
                + "\"documentFormattingProvider\":true,"
                + "\"documentRangeFormattingProvider\":true,"
                + "\"foldingRangeProvider\":true,"
                + "\"definitionProvider\":true,"
                + "\"referencesProvider\":true,"
                + "\"renameProvider\":{\"prepareProvider\":true},"
                + "\"signatureHelpProvider\":{\"triggerCharacters\":[\" \",\",\",\"(\"]},"
                + "\"workspaceSymbolProvider\":true,"
                + "\"semanticTokensProvider\":{\"legend\":{\"tokenTypes\":[" + SemanticTokenTypesJson
                + "],\"tokenModifiers\":[\"declaration\",\"readonly\"]},\"full\":true,\"range\":false},"
                + "\"codeActionProvider\":{\"codeActionKinds\":[\"quickfix\",\"refactor\"]}"
                + "},"
                + "\"serverInfo\":{\"name\":\"" + ServerName + "\",\"version\":\"" + ServerVersion + "\"}}";
        }

        private static void BuildIndex(string root)
        {
            try
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                {
                    return;
                }
                IdeProjectInfo info;
                string error;
                info = IdeProjectInfo.Detect(root, out error);
                List<string> files = info != null && info.LispFiles.Count > 0
                    ? info.LispFiles
                    : IdeProjectInfo.ScanLispFiles(root);
                _index = new LispWorkspaceIndex();
                int added = 0;
                for (int i = 0; i < files.Count && added < 1200; i++)
                {
                    try
                    {
                        if (File.Exists(files[i]))
                        {
                            _index.AddFile(files[i]);
                            added++;
                        }
                    }
                    catch
                    {
                        // 单个文件失败不影响整体
                    }
                }
                Log("索引完成：" + added + " 个文件，" + _index.DefinitionCount + " 个定义");
            }
            catch (Exception ex)
            {
                Log("索引失败: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // 文档同步 + 诊断
        // ------------------------------------------------------------------

        private static void DidOpen(JsonElement parameters)
        {
            JsonElement textDocument;
            if (!parameters.TryGetProperty("textDocument", out textDocument))
            {
                return;
            }
            string uri = GetString(textDocument, "uri");
            Doc doc = new Doc
            {
                Uri = uri,
                Path = PathFromUri(uri),
                Text = GetString(textDocument, "text") ?? string.Empty,
                LanguageId = GetString(textDocument, "languageId") ?? "autolisp",
                Version = GetInt(textDocument, "version")
            };
            _docs[uri] = doc;
            SyncDocToIndex(doc);
            PublishDiagnostics(doc);
        }

        /// <summary>
        /// 打开/编辑中的文档要立即进工作区索引。
        ///
        /// 工作区索引原本只扫磁盘，新建但未保存的文件根本不在里面 —— 于是在新文件里写一个 defun，
        /// 悬停、跳定义、查引用、重命名全部拿不到结果（VS Code 里表现成"语言服务器不干活"）。
        /// 这里把内存文本同步进索引；文件落盘后 didSave 会用磁盘内容再覆盖一次。
        /// </summary>
        private static void SyncDocToIndex(Doc doc)
        {
            if (doc == null || string.IsNullOrEmpty(doc.Path) || IsDcl(doc))
            {
                return;
            }
            try
            {
                _index.AddOrUpdate(doc.Path, doc.Text ?? string.Empty);
            }
            catch (Exception ex)
            {
                Log("同步索引失败: " + ex.Message);
            }
        }

        private static void DidChange(JsonElement parameters)
        {
            JsonElement textDocument;
            if (!parameters.TryGetProperty("textDocument", out textDocument))
            {
                return;
            }
            string uri = GetString(textDocument, "uri");
            Doc doc;
            if (uri == null || !_docs.TryGetValue(uri, out doc))
            {
                doc = new Doc { Uri = uri, Path = PathFromUri(uri) };
                _docs[uri ?? string.Empty] = doc;
            }
            JsonElement changes;
            if (parameters.TryGetProperty("contentChanges", out changes) && changes.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement change in changes.EnumerateArray())
                {
                    // 声明的是全量同步（change: 1），只取最后一份完整文本
                    string text = GetString(change, "text");
                    if (text != null)
                    {
                        doc.Text = text;
                    }
                }
            }
            doc.Version = GetInt(textDocument, "version");
            SyncDocToIndex(doc);
            PublishDiagnostics(doc);
        }

        private static void DidClose(JsonElement parameters)
        {
            JsonElement textDocument;
            if (!parameters.TryGetProperty("textDocument", out textDocument))
            {
                return;
            }
            string uri = GetString(textDocument, "uri");
            if (uri != null)
            {
                _docs.Remove(uri);
                // 缓冲区关掉时索引要跟着回到"磁盘真相"：没落盘的文件直接移出索引，
                // 已落盘的重扫一次，避免编辑中的内存文本残留在索引里。
                string path = PathFromUri(uri);
                if (!string.IsNullOrEmpty(path))
                {
                    try
                    {
                        if (File.Exists(path))
                        {
                            _index.AddFile(path);
                        }
                        else
                        {
                            _index.RemoveFile(path);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log("关闭文档时同步索引失败: " + ex.Message);
                    }
                }
                // 关掉文档时清空该文件的诊断
                SendNotification("textDocument/publishDiagnostics",
                    "{\"uri\":" + Quote(uri) + ",\"diagnostics\":[]}");
            }
        }

        private static void DidSave(JsonElement parameters)
        {
            JsonElement textDocument;
            if (!parameters.TryGetProperty("textDocument", out textDocument))
            {
                return;
            }
            string uri = GetString(textDocument, "uri");
            Doc doc;
            if (uri != null && _docs.TryGetValue(uri, out doc))
            {
                // 落盘后以磁盘内容为准（可能被格式化/外部工具改过）
                string path = doc.Path;
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    try
                    {
                        _index.AddFile(path);
                    }
                    catch (Exception ex)
                    {
                        Log("保存时重建索引失败: " + ex.Message);
                    }
                }
                else
                {
                    SyncDocToIndex(doc);
                }
                PublishDiagnostics(doc);
            }
        }

        private static void PublishDiagnostics(Doc doc)
        {
            if (doc == null || doc.Uri == null)
            {
                return;
            }
            string json;
            if (IsDcl(doc))
            {
                json = DclDiagnostics(doc);
            }
            else
            {
                json = LispDiagnostics(doc);
            }
            SendNotification("textDocument/publishDiagnostics", json);
        }

        private static string LispDiagnostics(Doc doc)
        {
            LispCheckResult result = LispFileInspector.CheckText(doc.Text, false);
            return Build(writer =>
            {
                writer.WriteStartObject();
                writer.WriteString("uri", doc.Uri);
                writer.WriteStartArray("diagnostics");
                foreach (LispDiagnostic diagnostic in result.Diagnostics)
                {
                    writer.WriteStartObject();
                    writer.WritePropertyName("range");
                    WriteRange(writer, diagnostic.Line - 1, diagnostic.Column - 1,
                        diagnostic.EndLine > 0 ? diagnostic.EndLine - 1 : diagnostic.Line - 1,
                        diagnostic.EndColumn > 0 ? diagnostic.EndColumn - 1 : diagnostic.Column);
                    writer.WriteNumber("severity", SeverityOf(diagnostic.Severity));
                    writer.WriteString("code", diagnostic.Code ?? string.Empty);
                    writer.WriteString("source", "freepress");
                    string message = diagnostic.Message ?? string.Empty;
                    if (!string.IsNullOrEmpty(diagnostic.Suggestion))
                    {
                        message += "\n建议: " + diagnostic.Suggestion;
                    }
                    writer.WriteString("message", message);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            });
        }

        private static string DclDiagnostics(Doc doc)
        {
            DclDocument document;
            string error;
            bool ok = DclParser.TryParse(doc.Text, out document, out error);
            return Build(writer =>
            {
                writer.WriteStartObject();
                writer.WriteString("uri", doc.Uri);
                writer.WriteStartArray("diagnostics");
                if (!ok)
                {
                    writer.WriteStartObject();
                    writer.WritePropertyName("range");
                    WriteRange(writer, 0, 0, 0, 1);
                    writer.WriteNumber("severity", 1);
                    writer.WriteString("source", "freepress-dcl");
                    writer.WriteString("message", error ?? "DCL 解析失败");
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            });
        }

        private static int SeverityOf(DiagnosticSeverity severity)
        {
            switch (severity)
            {
                case DiagnosticSeverity.Error: return 1;
                case DiagnosticSeverity.Warning: return 2;
                default: return 3;
            }
        }

        // ------------------------------------------------------------------
        // 补全
        // ------------------------------------------------------------------

        private static string Completion(JsonElement parameters)
        {
            Doc doc = GetDoc(parameters);
            if (doc == null)
            {
                return "{\"isIncomplete\":false,\"items\":[]}";
            }
            int offset = OffsetOf(doc.Text, parameters);
            string prefix = PrefixAt(doc.Text, offset, IsLispSymbolChar);
            List<CompletionEntry> items = new List<CompletionEntry>();

            if (!IsDcl(doc))
            {
                IList<LispCompletionItem> builtin = LispFunctionDatabase.Instance.GetCompletionItems(prefix, 200);
                for (int i = 0; i < builtin.Count; i++)
                {
                    LispCompletionItem item = builtin[i];
                    items.Add(new CompletionEntry
                    {
                        Label = item.Text,
                        Detail = Trim(item.Description, 120),
                        InsertText = string.IsNullOrEmpty(item.InsertText) ? item.Text : item.InsertText,
                        Kind = item.IsSnippet ? 15 : 3,
                        Snippet = item.IsSnippet ? item.SnippetTemplate : null
                    });
                }
                // 系统变量：与函数分开取，避免被当成可调用函数
                IList<string> sysvars = LispFunctionDatabase.Instance.GetSystemVariableCompletions(prefix, 60);
                for (int i = 0; i < sysvars.Count; i++)
                {
                    string sv = sysvars[i];
                    items.Add(new CompletionEntry
                    {
                        Label = sv,
                        Detail = "系统变量  " + (LispFunctionDatabase.Instance.GetSystemVariableDescription(sv) ?? string.Empty),
                        InsertText = sv,
                        Kind = 6
                    });
                }

                // 反应器事件标识（:vlr-modified 之类），只在输入 : 开头时才提示
                if (prefix.Length > 0 && prefix[0] == ':')
                {
                    IList<string> events = FreePress.Debugger.Core.VlrEventCatalog.Completions(prefix, 200);
                    for (int i = 0; i < events.Count; i++)
                    {
                        string ev = events[i];
                        string note = FreePress.Debugger.Core.VlrEventCatalog.GetDescription(ev);
                        items.Add(new CompletionEntry
                        {
                            Label = ev,
                            Detail = string.IsNullOrEmpty(note) ? "反应器事件" : "反应器事件  " + note,
                            InsertText = ev,
                            Kind = 20
                        });
                    }
                }

                // 工程内自定义函数
                foreach (LispFunctionDefinition definition in _index.AllDefinitions)
                {
                    if (items.Count >= 400)
                    {
                        break;
                    }
                    if (!string.IsNullOrEmpty(prefix)
                        && definition.Name.IndexOf(prefix, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }
                    items.Add(new CompletionEntry
                    {
                        Label = definition.Name,
                        Detail = (definition.IsCommand ? "命令" : "函数") + "  " + definition.Signature,
                        InsertText = definition.Name,
                        Kind = 3
                    });
                }
            }
            else
            {
                string[] tiles = { ":dialog", ":row", ":column", ":boxed_column", ":boxed_row", ":boxed_radio_column",
                    ":boxed_radio_row", ":radio_row", ":radio_column", ":edit_box", ":text", ":button", ":toggle",
                    ":radio_button", ":list_box", ":popup_list", ":slider", ":image_button", ":image", ":paragraph",
                    ":spacer", ":errtile", ":concatenate", ":ok_only", ":ok_cancel", ":ok_cancel_help" };
                for (int i = 0; i < tiles.Length; i++)
                {
                    items.Add(new CompletionEntry
                    {
                        Label = tiles[i],
                        Detail = "DCL 控件",
                        InsertText = tiles[i] + " { }",
                        Kind = 14
                    });
                }
                IList<string> dclKeys = FreePress.Debugger.Core.DclKeyCatalog.Completions(prefix, 200);
                for (int i = 0; i < dclKeys.Count; i++)
                {
                    items.Add(new CompletionEntry
                    {
                        Label = dclKeys[i],
                        Detail = "DCL 属性/取值",
                        InsertText = dclKeys[i] + " = ",
                        Kind = 10
                    });
                }
            }

            return Build(writer =>
            {
                writer.WriteStartObject();
                writer.WriteBoolean("isIncomplete", false);
                writer.WriteStartArray("items");
                foreach (CompletionEntry item in items)
                {
                    writer.WriteStartObject();
                    writer.WriteString("label", item.Label);
                    writer.WriteNumber("kind", item.Kind);
                    if (!string.IsNullOrEmpty(item.Detail))
                    {
                        writer.WriteString("detail", item.Detail);
                    }
                    writer.WriteString("insertText", item.InsertText);
                    if (item.Snippet != null)
                    {
                        writer.WriteNumber("insertTextFormat", 2);
                        writer.WriteString("insertText", item.Snippet);
                    }
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            });
        }

        private sealed class CompletionEntry
        {
            public string Label;
            public string Detail;
            public string InsertText;
            public int Kind;
            public string Snippet;
        }

        // ------------------------------------------------------------------
        // 悬停
        // ------------------------------------------------------------------

        private static string Hover(JsonElement parameters)
        {
            Doc doc = GetDoc(parameters);
            if (doc == null)
            {
                return "null";
            }
            int offset = OffsetOf(doc.Text, parameters);
            int start;
            string symbol = SymbolAt(doc.Text, offset, IsLispSymbolChar, out start);
            if (symbol.Length == 0)
            {
                return "null";
            }

            StringBuilder markdown = new StringBuilder();
            LispBuiltinFunction builtin = IsDcl(doc) ? null : LispFunctionDatabase.Instance.Find(symbol);
            if (builtin != null)
            {
                markdown.Append("```lisp\n").Append(builtin.Signature).Append("\n```\n\n");
                markdown.Append(builtin.DisplayDescription).Append('\n');
                if (!string.IsNullOrEmpty(builtin.DisplayParameters))
                {
                    markdown.Append("\n**参数**：").Append(builtin.DisplayParameters).Append('\n');
                }
                if (!string.IsNullOrEmpty(builtin.ReturnZh))
                {
                    markdown.Append("**返回**：").Append(builtin.ReturnZh).Append('\n');
                }
                if (!string.IsNullOrEmpty(builtin.Example))
                {
                    markdown.Append("\n```lisp\n").Append(builtin.Example).Append("\n```\n");
                }
            }
            else if (LispFunctionDatabase.Instance.IsSystemVariable(symbol))
            {
                string upper = symbol.ToUpperInvariant();
                markdown.Append("```lisp\n(getvar \"").Append(upper).Append("\")\n```\n\n");
                markdown.Append("**AutoCAD 系统变量**");
                string sysDesc = LispFunctionDatabase.Instance.GetSystemVariableDescription(symbol);
                if (!string.IsNullOrEmpty(sysDesc))
                {
                    markdown.Append("：").Append(sysDesc);
                }
                markdown.Append("\n读取用 `(getvar \"").Append(upper)
                    .Append("\")`，修改用 `(setvar \"").Append(upper).Append("\" 值)`。\n");
            }
            else
            {
                LispFunctionDefinition definition = _index.FindDefinition(symbol);
                if (definition != null)
                {
                    markdown.Append("```lisp\n").Append(definition.Signature).Append("\n```\n\n");
                    markdown.Append(definition.IsCommand ? "**命令**" : "**函数**")
                        .Append(" · ").Append(System.IO.Path.GetFileName(definition.FilePath ?? string.Empty))
                        .Append(':').Append(definition.Line).Append('\n');
                    if (definition.Parameters.Count > 0)
                    {
                        markdown.Append("参数: ").Append(string.Join(", ", definition.Parameters)).Append('\n');
                    }
                }
            }
            if (markdown.Length == 0)
            {
                return "null";
            }

            return Build(writer =>
            {
                writer.WriteStartObject();
                writer.WriteStartObject("contents");
                writer.WriteString("kind", "markdown");
                writer.WriteString("value", markdown.ToString());
                writer.WriteEndObject();
                writer.WritePropertyName("range");
                WriteRange(writer, LineOf(doc.Text, start), offset - LineStart(doc.Text, start), LineOf(doc.Text, offset), offset - LineStart(doc.Text, offset));
                writer.WriteEndObject();
            });
        }

        // ------------------------------------------------------------------
        // 大纲 / 折叠
        // ------------------------------------------------------------------

        private static string DocumentSymbols(JsonElement parameters)
        {
            Doc doc = GetDoc(parameters);
            if (doc == null)
            {
                return "[]";
            }
            if (IsDcl(doc))
            {
                DclDocument document;
                string error;
                if (!DclParser.TryParse(doc.Text, out document, out error))
                {
                    return "[]";
                }
                return Build(writer =>
                {
                    writer.WriteStartArray();
                    for (int i = 0; i < document.Dialogs.Count; i++)
                    {
                        WriteDclSymbol(writer, document.Dialogs[i]);
                    }
                    writer.WriteEndArray();
                });
            }

            List<LispOutlineItem> outline = LispEditorServices.Outline(doc.Text);
            return Build(writer =>
            {
                writer.WriteStartArray();
                foreach (LispOutlineItem item in outline)
                {
                    int line = Math.Max(0, item.Line - 1);
                    writer.WriteStartObject();
                    writer.WriteString("name", item.Name);
                    writer.WriteNumber("kind", item.IsCommand ? 6 : 12);
                    writer.WriteString("detail", item.IsCommand ? "命令" : "函数");
                    writer.WritePropertyName("range");
                    WriteRange(writer, line, 0, line, 1);
                    writer.WritePropertyName("selectionRange");
                    WriteRange(writer, line, 0, line, 1);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            });
        }

        private static void WriteDclSymbol(Utf8JsonWriter writer, DclTile tile)
        {
            int line = Math.Max(0, tile.Line - 1);
            writer.WriteStartObject();
            writer.WriteString("name", string.IsNullOrEmpty(tile.Name) ? tile.DisplayName : tile.Name);
            writer.WriteNumber("kind", tile.Type == "dialog" ? 2 : (tile.IsContainer ? 2 : 5));
            writer.WriteString("detail", ":" + tile.Type);
            writer.WritePropertyName("range");
            WriteRange(writer, line, 0, line, 1);
            writer.WritePropertyName("selectionRange");
            WriteRange(writer, line, 0, line, 1);
            writer.WriteEndObject();
        }

        private static string FoldingRanges(JsonElement parameters)
        {
            Doc doc = GetDoc(parameters);
            if (doc == null)
            {
                return "[]";
            }
            List<int[]> ranges = IsDcl(doc) ? DclFoldRanges(doc.Text) : LispFoldRanges(doc.Text);
            return Build(writer =>
            {
                writer.WriteStartArray();
                foreach (int[] range in ranges)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("startLine", range[0]);
                    writer.WriteNumber("endLine", range[1]);
                    writer.WriteString("kind", "region");
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            });
        }

        private static List<int[]> LispFoldRanges(string text)
        {
            List<int[]> ranges = new List<int[]>();
            Stack<int> open = new Stack<int>();
            bool inString = false;
            int line = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\n')
                {
                    line++;
                    continue;
                }
                if (inString)
                {
                    if (c == '\\')
                    {
                        i++;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    continue;
                }
                if (c == ';')
                {
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                    }
                    line++;
                    continue;
                }
                if (c == '(')
                {
                    open.Push(line);
                }
                else if (c == ')' && open.Count > 0)
                {
                    int start = open.Pop();
                    if (line > start)
                    {
                        ranges.Add(new[] { start, line });
                    }
                }
            }
            return ranges;
        }

        private static List<int[]> DclFoldRanges(string text)
        {
            List<int[]> ranges = new List<int[]>();
            Stack<int> open = new Stack<int>();
            bool inString = false;
            int line = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\n')
                {
                    line++;
                    continue;
                }
                if (inString)
                {
                    if (c == '\\')
                    {
                        i++;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    continue;
                }
                if (c == '{')
                {
                    open.Push(line);
                }
                else if (c == '}' && open.Count > 0)
                {
                    int start = open.Pop();
                    if (line > start)
                    {
                        ranges.Add(new[] { start, line });
                    }
                }
            }
            return ranges;
        }

        // ------------------------------------------------------------------
        // 格式化
        // ------------------------------------------------------------------

        private static string Format(JsonElement parameters, bool range)
        {
            Doc doc = GetDoc(parameters);
            if (doc == null)
            {
                return "[]";
            }
            string formatted;
            if (IsDcl(doc))
            {
                DclDocument document;
                string error;
                if (!DclParser.TryParse(doc.Text, out document, out error))
                {
                    return "[]";
                }
                formatted = document.ToSource();
            }
            else
            {
                string error;
                formatted = LispEditorServices.FormatStyled(doc.Text, false, out error);
                if (!string.IsNullOrEmpty(error))
                {
                    return "[]";
                }
            }
            return Build(writer =>
            {
                writer.WriteStartArray();
                writer.WriteStartObject();
                writer.WritePropertyName("range");
                WriteRange(writer, 0, 0, LastLine(doc.Text), LastLineLength(doc.Text));
                writer.WriteString("newText", formatted);
                writer.WriteEndObject();
                writer.WriteEndArray();
            });
        }

        // ------------------------------------------------------------------
        // 导航
        // ------------------------------------------------------------------

        private static string Definition(JsonElement parameters)
        {
            Doc doc = GetDoc(parameters);
            if (doc == null || IsDcl(doc))
            {
                return "null";
            }
            string symbol = SymbolAt(doc.Text, OffsetOf(doc.Text, parameters), IsLispSymbolChar, out _);
            if (string.IsNullOrEmpty(symbol))
            {
                return "null";
            }
            IEnumerable<LispFunctionDefinition> definitions = _index.FindDefinitions(symbol);
            return Build(writer =>
            {
                writer.WriteStartArray();
                foreach (LispFunctionDefinition definition in definitions)
                {
                    writer.WriteStartObject();
                    writer.WriteString("uri", UriFromPath(definition.FilePath));
                    writer.WritePropertyName("range");
                    WriteRange(writer, Math.Max(0, definition.Line - 1), Math.Max(0, definition.Column - 1),
                        Math.Max(0, definition.Line - 1), Math.Max(0, definition.Column));
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            });
        }

        private static string References(JsonElement parameters)
        {
            Doc doc = GetDoc(parameters);
            if (doc == null || IsDcl(doc))
            {
                return "[]";
            }
            string symbol = SymbolAt(doc.Text, OffsetOf(doc.Text, parameters), IsLispSymbolChar, out _);
            if (string.IsNullOrEmpty(symbol))
            {
                return "[]";
            }
            List<LispReference> references = LispReferenceSearcher.FindReferences(symbol, doc.Path, doc.Text, _index);
            return Build(writer =>
            {
                writer.WriteStartArray();
                foreach (LispReference reference in references)
                {
                    writer.WriteStartObject();
                    writer.WriteString("uri", UriFromPath(string.IsNullOrEmpty(reference.FilePath) ? doc.Path : reference.FilePath));
                    writer.WritePropertyName("range");
                    WriteRange(writer, Math.Max(0, reference.Line - 1), Math.Max(0, reference.Column - 1),
                        Math.Max(0, reference.Line - 1), Math.Max(0, reference.Column - 1 + Math.Max(1, symbol.Length)));
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            });
        }

        private static string PrepareRename(JsonElement parameters)
        {
            Doc doc = GetDoc(parameters);
            if (doc == null || IsDcl(doc))
            {
                return "null";
            }
            int offset = OffsetOf(doc.Text, parameters);
            int start;
            string symbol = SymbolAt(doc.Text, offset, IsLispSymbolChar, out start);
            if (string.IsNullOrEmpty(symbol))
            {
                return "null";
            }
            int line = LineOf(doc.Text, start);
            int end = start + symbol.Length;
            return Build(writer =>
            {
                writer.WriteStartObject();
                writer.WritePropertyName("range");
                WriteRange(writer, line, start - LineStart(doc.Text, start), LineOf(doc.Text, end), end - LineStart(doc.Text, end));
                writer.WriteString("placeholder", symbol);
                writer.WriteEndObject();
            });
        }

        private static string Rename(JsonElement parameters)
        {
            Doc doc = GetDoc(parameters);
            if (doc == null || IsDcl(doc))
            {
                return "null";
            }
            string newName = GetString(parameters, "newName");
            if (string.IsNullOrEmpty(newName) || !LispReferenceSearcher.IsValidSymbolName(newName))
            {
                return "null";
            }
            string symbol = SymbolAt(doc.Text, OffsetOf(doc.Text, parameters), IsLispSymbolChar, out _);
            if (string.IsNullOrEmpty(symbol))
            {
                return "null";
            }
            List<LispReference> references = LispReferenceSearcher.FindReferences(symbol, doc.Path, doc.Text, _index);
            return Build(writer =>
            {
                writer.WriteStartObject();
                writer.WriteStartObject("changes");
                foreach (IGrouping<string, LispReference> group in references.GroupBy(r =>
                    string.IsNullOrEmpty(r.FilePath) ? doc.Uri : UriFromPath(r.FilePath)))
                {
                    writer.WriteStartArray(group.Key);
                    foreach (LispReference reference in group)
                    {
                        writer.WriteStartObject();
                        writer.WritePropertyName("range");
                        WriteRange(writer, Math.Max(0, reference.Line - 1), Math.Max(0, reference.Column - 1),
                            Math.Max(0, reference.Line - 1), Math.Max(0, reference.Column - 1 + symbol.Length));
                        writer.WriteString("newText", newName);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                }
                writer.WriteEndObject();
                writer.WriteEndObject();
            });
        }

        private static string SignatureHelp(JsonElement parameters)
        {
            Doc doc = GetDoc(parameters);
            if (doc == null || IsDcl(doc))
            {
                return "null";
            }
            int offset = OffsetOf(doc.Text, parameters);
            string function = EnclosingFunction(doc.Text, offset, out int activeParameter);
            if (string.IsNullOrEmpty(function))
            {
                return "null";
            }
            LispBuiltinFunction builtin = LispFunctionDatabase.Instance.Find(function);
            if (builtin == null)
            {
                return "null";
            }
            string callTip = LispFunctionDatabase.Instance.GetCallTip(function);
            string label = string.IsNullOrEmpty(callTip) ? builtin.Signature : callTip;
            return Build(writer =>
            {
                writer.WriteStartObject();
                writer.WriteStartArray("signatures");
                writer.WriteStartObject();
                writer.WriteString("label", label);
                writer.WriteString("documentation", builtin.DisplayDescription);
                writer.WriteEndObject();
                writer.WriteEndArray();
                writer.WriteNumber("activeSignature", 0);
                writer.WriteNumber("activeParameter", Math.Max(0, activeParameter));
                writer.WriteEndObject();
            });
        }

        /// <summary>
        /// 找出光标所在的 (函数 调用，并数一下已经写了几个参数。
        ///
        /// 必须从头正向扫描：从光标往回扫时，字符串里的引号是"成对"的，反向看只是奇偶翻转，
        /// 一旦光标在某段字符串里就会把整行错判成字符串（之前 signatureHelp 返回 null 就是这个原因）。
        /// AutoLISP 用空格分隔参数，所以按"空白 → 非空白"的跳变计参数个数。
        /// </summary>
        private static string EnclosingFunction(string text, int offset, out int activeParameter)
        {
            activeParameter = 0;
            bool inString = false;
            Stack<string[]> stack = new Stack<string[]>();   // [name, args, inArg]
            int limit = Math.Min(offset, text.Length);
            for (int i = 0; i < limit; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (c == '\\')
                    {
                        i++;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    MarkArgument(stack);
                    continue;
                }
                if (c == ';')
                {
                    while (i < limit && text[i] != '\n')
                    {
                        i++;
                    }
                    continue;
                }
                if (char.IsWhiteSpace(c))
                {
                    if (stack.Count > 0)
                    {
                        stack.Peek()[2] = "0";
                    }
                    continue;
                }
                if (c == '(')
                {
                    MarkArgument(stack);
                    int j = i + 1;
                    while (j < limit && char.IsWhiteSpace(text[j]))
                    {
                        j++;
                    }
                    int start = j;
                    while (j < limit && IsLispSymbolChar(text[j]))
                    {
                        j++;
                    }
                    string name = j > start ? text.Substring(start, j - start) : string.Empty;
                    stack.Push(new[] { name, name.Length > 0 ? "1" : "0", "1" });
                    continue;
                }
                if (c == ')')
                {
                    if (stack.Count > 0)
                    {
                        stack.Pop();
                    }
                    continue;
                }
                MarkArgument(stack);
            }
            if (stack.Count == 0)
            {
                return null;
            }
            string[] top = stack.Peek();
            int args;
            int.TryParse(top[1], out args);
            activeParameter = Math.Max(0, args - 1);
            return string.IsNullOrEmpty(top[0]) ? null : top[0];
        }

        /// <summary>在当前最内层列表里标记"又一个参数开始了"。</summary>
        private static void MarkArgument(Stack<string[]> stack)
        {
            if (stack.Count == 0)
            {
                return;
            }
            string[] top = stack.Peek();
            if (top[2] == "1")
            {
                return;   // 同一个参数的后续字符
            }
            int args;
            int.TryParse(top[1], out args);
            top[1] = (args + 1).ToString();
            top[2] = "1";
        }

        // ------------------------------------------------------------------
        // 语义着色（semanticTokens）
        //
        // 为什么在已有语法高亮之外还要这个：tmLanguage 只能按正则着色，分不清
        // "这个符号是内建函数、工程里自定义的函数，还是普通变量"。语义着色靠的是
        // 函数库 + 工作区索引，同一个名字在不同工程里能给出不同颜色，
        // 也让"拼错函数名"在颜色上一眼就能看出来。
        // ------------------------------------------------------------------

        private const string SemanticTokenTypesJson =
            "\"keyword\",\"function\",\"variable\",\"parameter\",\"string\",\"number\",\"comment\",\"operator\",\"property\",\"type\"";

        private const int TokKeyword = 0;
        private const int TokFunction = 1;
        private const int TokVariable = 2;
        private const int TokParameter = 3;
        private const int TokString = 4;
        private const int TokNumber = 5;
        private const int TokComment = 6;
        private const int TokOperator = 7;
        private const int TokProperty = 8;
        private const int TokType = 9;

        private static string SemanticTokens(JsonElement parameters)
        {
            Doc doc = GetDoc(parameters);
            if (doc == null)
            {
                return "{\"data\":[]}";
            }
            List<SemanticToken> tokens = IsDcl(doc)
                ? ScanDclTokens(doc.Text)
                : ScanLispTokens(doc.Text);
            return Build(writer =>
            {
                writer.WriteStartObject();
                writer.WriteStartArray("data");
                int lastLine = 0;
                int lastChar = 0;
                foreach (SemanticToken token in tokens)
                {
                    int deltaLine = token.Line - lastLine;
                    int deltaChar = deltaLine == 0 ? token.Character - lastChar : token.Character;
                    writer.WriteNumberValue(deltaLine);
                    writer.WriteNumberValue(deltaChar);
                    writer.WriteNumberValue(token.Length);
                    writer.WriteNumberValue(token.Type);
                    writer.WriteNumberValue(token.Modifiers);
                    lastLine = token.Line;
                    lastChar = token.Character;
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            });
        }

        private struct SemanticToken
        {
            public int Line;
            public int Character;
            public int Length;
            public int Type;
            public int Modifiers;
        }

        private static bool IsOperatorSymbol(string symbol)
        {
            switch (symbol)
            {
                case "+":
                case "-":
                case "*":
                case "/":
                case "=":
                case "/=":
                case "<":
                case ">":
                case "<=":
                case ">=":
                case "1+":
                case "1-":
                case "and":
                case "or":
                case "not":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>AutoLISP 词法扫描（够语义着色用：注释/字符串/数字/符号，符号再分函数与变量）。</summary>
        private static List<SemanticToken> ScanLispTokens(string text)
        {
            List<SemanticToken> tokens = new List<SemanticToken>();
            int line = 0;
            int character = 0;
            int i = 0;
            // 记录 defun 之后第一个符号是"定义处"，给它 declaration 修饰
            bool afterDefun = false;
            while (i < text.Length && tokens.Count < 40000)
            {
                char c = text[i];
                if (c == '\n')
                {
                    line++;
                    character = 0;
                    i++;
                    continue;
                }
                if (char.IsWhiteSpace(c))
                {
                    character++;
                    i++;
                    continue;
                }
                if (c == ';')
                {
                    int start = i;
                    int startChar = character;
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                        character++;
                    }
                    tokens.Add(new SemanticToken
                    {
                        Line = line,
                        Character = startChar,
                        Length = i - start,
                        Type = TokComment
                    });
                    continue;
                }
                if (c == '"')
                {
                    int startChar = character;
                    int start = i;
                    i++;
                    character++;
                    while (i < text.Length)
                    {
                        if (text[i] == '\\' && i + 1 < text.Length)
                        {
                            i += 2;
                            character += 2;
                            continue;
                        }
                        if (text[i] == '"')
                        {
                            i++;
                            character++;
                            break;
                        }
                        if (text[i] == '\n')
                        {
                            break;   // 未闭合字符串，别把后面整篇吞掉
                        }
                        i++;
                        character++;
                    }
                    tokens.Add(new SemanticToken
                    {
                        Line = line,
                        Character = startChar,
                        Length = i - start,
                        Type = TokString
                    });
                    continue;
                }
                if (char.IsDigit(c) || (c == '-' && i + 1 < text.Length && char.IsDigit(text[i + 1])))
                {
                    int startChar = character;
                    int start = i;
                    i++;
                    character++;
                    while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '.' || text[i] == 'e'
                        || text[i] == 'E' || ((text[i] == '+' || text[i] == '-') && (text[i - 1] == 'e' || text[i - 1] == 'E'))))
                    {
                        i++;
                        character++;
                    }
                    tokens.Add(new SemanticToken
                    {
                        Line = line,
                        Character = startChar,
                        Length = i - start,
                        Type = TokNumber
                    });
                    continue;
                }
                if (IsLispSymbolChar(c))
                {
                    int startChar = character;
                    int start = i;
                    while (i < text.Length && IsLispSymbolChar(text[i]))
                    {
                        i++;
                        character++;
                    }
                    string symbol = text.Substring(start, i - start);
                    int type;
                    int modifiers = 0;
                    if (afterDefun)
                    {
                        type = TokFunction;
                        modifiers = 1;   // declaration
                        afterDefun = false;
                    }
                    else if (IsOperatorSymbol(symbol))
                    {
                        type = TokOperator;
                    }
                    else if (LispFunctionDatabase.Instance.Find(symbol) != null
                        || _index.FindDefinition(symbol) != null)
                    {
                        type = TokFunction;
                    }
                    else if (symbol.StartsWith(":", StringComparison.Ordinal))
                    {
                        type = TokKeyword;
                    }
                    else if (symbol.Length >= 2 && symbol[0] == '*' && symbol[symbol.Length - 1] == '*')
                    {
                        type = TokVariable;   // *error* 这类全局变量单独一档，先按变量着色
                    }
                    else
                    {
                        type = TokVariable;
                    }
                    if (string.Equals(symbol, "defun", StringComparison.OrdinalIgnoreCase))
                    {
                        type = TokKeyword;
                        afterDefun = true;
                    }
                    else if (string.Equals(symbol, "defun-q", StringComparison.OrdinalIgnoreCase))
                    {
                        type = TokKeyword;
                        afterDefun = true;
                    }
                    tokens.Add(new SemanticToken
                    {
                        Line = line,
                        Character = startChar,
                        Length = i - start,
                        Type = type,
                        Modifiers = modifiers
                    });
                    continue;
                }
                character++;
                i++;
            }
            return tokens;
        }

        /// <summary>DCL：`:tile_type` 着色成 type，`属性 = 值` 的属性名着色成 property。</summary>
        private static List<SemanticToken> ScanDclTokens(string text)
        {
            List<SemanticToken> tokens = new List<SemanticToken>();
            int line = 0;
            int character = 0;
            int i = 0;
            bool expectValue = false;    // 刚扫过 '='，下一个标识符是值（不特别着色）
            while (i < text.Length && tokens.Count < 40000)
            {
                char c = text[i];
                if (c == '\n')
                {
                    line++;
                    character = 0;
                    i++;
                    expectValue = false;
                    continue;
                }
                if (char.IsWhiteSpace(c))
                {
                    character++;
                    i++;
                    continue;
                }
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    int startChar = character;
                    int start = i;
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                        character++;
                    }
                    tokens.Add(new SemanticToken { Line = line, Character = startChar, Length = i - start, Type = TokComment });
                    continue;
                }
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    int startChar = character;
                    int startLine = line;
                    int start = i;
                    i += 2;
                    character += 2;
                    while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/'))
                    {
                        if (text[i] == '\n')
                        {
                            line++;
                            character = 0;
                        }
                        else
                        {
                            character++;
                        }
                        i++;
                    }
                    i = Math.Min(text.Length, i + 2);
                    tokens.Add(new SemanticToken
                    {
                        Line = startLine,
                        Character = startChar,
                        Length = Math.Min(i - start, 400),
                        Type = TokComment
                    });
                    continue;
                }
                if (c == '"')
                {
                    int startChar = character;
                    int start = i;
                    i++;
                    character++;
                    while (i < text.Length && text[i] != '"' && text[i] != '\n')
                    {
                        if (text[i] == '\\' && i + 1 < text.Length)
                        {
                            i += 2;
                            character += 2;
                            continue;
                        }
                        i++;
                        character++;
                    }
                    if (i < text.Length && text[i] == '"')
                    {
                        i++;
                        character++;
                    }
                    tokens.Add(new SemanticToken { Line = line, Character = startChar, Length = i - start, Type = TokString });
                    expectValue = false;
                    continue;
                }
                if (c == '=')
                {
                    tokens.Add(new SemanticToken { Line = line, Character = character, Length = 1, Type = TokOperator });
                    expectValue = true;
                    i++;
                    character++;
                    continue;
                }
                if (c == ':')
                {
                    // :dialog / :row / :edit_box …
                    int startChar = character;
                    int start = i;
                    i++;
                    character++;
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_'))
                    {
                        i++;
                        character++;
                    }
                    tokens.Add(new SemanticToken { Line = line, Character = startChar, Length = i - start, Type = TokType });
                    continue;
                }
                if (char.IsDigit(c))
                {
                    int startChar = character;
                    int start = i;
                    while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '.'))
                    {
                        i++;
                        character++;
                    }
                    tokens.Add(new SemanticToken { Line = line, Character = startChar, Length = i - start, Type = TokNumber });
                    continue;
                }
                if (char.IsLetter(c) || c == '_')
                {
                    int startChar = character;
                    int start = i;
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_'))
                    {
                        i++;
                        character++;
                    }
                    tokens.Add(new SemanticToken
                    {
                        Line = line,
                        Character = startChar,
                        Length = i - start,
                        Type = expectValue ? TokVariable : TokProperty
                    });
                    expectValue = false;
                    continue;
                }
                character++;
                i++;
            }
            return tokens;
        }

        // ------------------------------------------------------------------
        // 代码动作（codeAction）：把"知道了问题"变成"一键改好"
        // ------------------------------------------------------------------

        private static string CodeActions(JsonElement parameters)
        {
            Doc doc = GetDoc(parameters);
            if (doc == null || IsDcl(doc))
            {
                return "[]";
            }
            // codeAction 的请求参数是 range（不是 position），这里按 range.start 定位
            int offset = OffsetOfRange(doc.Text, parameters);
            return Build(writer =>
            {
                writer.WriteStartArray();
                WriteBracketFix(doc, writer);
                WriteErrorGuardFix(doc, offset, writer);
                WriteUndefinedFunctionStub(doc, offset, writer);
                writer.WriteEndArray();
            });
        }

        /// <summary>整份文档右括号不够 → 提供"在末尾补齐 N 个右括号"。</summary>
        private static void WriteBracketFix(Doc doc, Utf8JsonWriter writer)
        {
            int balance = 0;
            bool inString = false;
            int missing = 0;
            for (int i = 0; i < doc.Text.Length; i++)
            {
                char c = doc.Text[i];
                if (inString)
                {
                    if (c == '\\')
                    {
                        i++;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }
                    continue;
                }
                if (c == ';')
                {
                    while (i < doc.Text.Length && doc.Text[i] != '\n')
                    {
                        i++;
                    }
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                }
                else if (c == '(')
                {
                    balance++;
                }
                else if (c == ')')
                {
                    balance--;
                    if (balance < 0)
                    {
                        balance = 0;
                        missing++;   // 多出来的右括号，先不管（语法检查会报）
                    }
                }
            }
            if (balance <= 0)
            {
                return;
            }
            int endLine = LineOf(doc.Text, doc.Text.Length);
            int endChar = doc.Text.Length - LineStart(doc.Text, doc.Text.Length);
            string insert = new string(')', balance);
            writer.WriteStartObject();
            writer.WriteString("title", "补齐 " + balance + " 个缺失的右括号");
            writer.WriteString("kind", "quickfix");
            writer.WriteStartObject("edit");
            writer.WriteStartObject("changes");
            writer.WriteStartArray(doc.Uri);
            writer.WriteStartObject();
            writer.WritePropertyName("range");
            WriteRange(writer, endLine, endChar, endLine, endChar);
            writer.WriteString("newText", insert);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        /// <summary>当前 defun 里有 setvar/command 却没有 *error* → 提供加保护的改写。</summary>
        private static void WriteErrorGuardFix(Doc doc, int offset, Utf8JsonWriter writer)
        {
            string name;
            int defunStart;
            int bodyStart;
            int defunEnd;
            if (!FindEnclosingDefun(doc.Text, offset, out name, out defunStart, out bodyStart, out defunEnd))
            {
                return;
            }
            string body = doc.Text.Substring(bodyStart, Math.Max(0, defunEnd - bodyStart));
            bool needsGuard = (body.IndexOf("(setvar", StringComparison.OrdinalIgnoreCase) >= 0
                    || body.IndexOf("(command", StringComparison.OrdinalIgnoreCase) >= 0)
                && body.IndexOf("*error*", StringComparison.Ordinal) < 0;
            if (!needsGuard)
            {
                return;
            }
            int line = LineOf(doc.Text, bodyStart);
            int character = bodyStart - LineStart(doc.Text, bodyStart);
            string template =
                "\n  (setq *error* (lambda (msg)\n"
                + "            (setvar \"OSMODE\" 1)\n"
                + "            (setvar \"CMDECHO\" 1)\n"
                + "            (princ (strcat \"\\n已中断: \" (if msg msg \"未知\")))\n"
                + "            (princ)))\n";
            writer.WriteStartObject();
            writer.WriteString("title", "为 " + name + " 加 *error* 现场恢复");
            writer.WriteString("kind", "refactor.rewrite");
            writer.WriteStartObject("edit");
            writer.WriteStartObject("changes");
            writer.WriteStartArray(doc.Uri);
            writer.WriteStartObject();
            writer.WritePropertyName("range");
            WriteRange(writer, line, character, line, character);
            writer.WriteString("newText", template);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        /// <summary>光标处的函数既不是内建也没在工程里定义 → 提供生成 defun 存根。</summary>
        private static void WriteUndefinedFunctionStub(Doc doc, int offset, Utf8JsonWriter writer)
        {
            int start;
            string symbol = SymbolAt(doc.Text, offset, IsLispSymbolChar, out start);
            if (string.IsNullOrEmpty(symbol) || IsOperatorSymbol(symbol)
                || LispFunctionDatabase.Instance.Find(symbol) != null)
            {
                return;
            }
            if (_index.FindDefinition(symbol) != null)
            {
                return;
            }
            // 只在"确实是调用位置"时提示（前面是左括号或空白），避免给普通变量生成函数
            int probe = start - 1;
            while (probe >= 0 && (doc.Text[probe] == ' ' || doc.Text[probe] == '\t'))
            {
                probe--;
            }
            if (probe < 0 || doc.Text[probe] != '(')
            {
                return;
            }
            int endLine = LineOf(doc.Text, doc.Text.Length);
            int endChar = doc.Text.Length - LineStart(doc.Text, doc.Text.Length);
            string stub = "\n\n(defun " + symbol + " ( / )\n  ;; TODO: 补上实现\n  (princ)\n)\n";
            writer.WriteStartObject();
            writer.WriteString("title", "生成 " + symbol + " 的 defun 存根");
            writer.WriteString("kind", "quickfix");
            writer.WriteStartObject("edit");
            writer.WriteStartObject("changes");
            writer.WriteStartArray(doc.Uri);
            writer.WriteStartObject();
            writer.WritePropertyName("range");
            WriteRange(writer, endLine, endChar, endLine, endChar);
            writer.WriteString("newText", stub);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        /// <summary>找出包住 offset 的最内层 (defun name args body...)，给出身体起点与结束位置。</summary>
        private static bool FindEnclosingDefun(string text, int offset, out string name,
            out int defunStart, out int bodyStart, out int defunEnd)
        {
            name = null;
            defunStart = -1;
            bodyStart = -1;
            defunEnd = -1;
            Stack<int> open = new Stack<int>();
            bool inString = false;
            int bestOpen = -1;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (c == '\\')
                    {
                        i++;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }
                    continue;
                }
                if (c == ';')
                {
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                    }
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    continue;
                }
                if (c == '(')
                {
                    open.Push(i);
                }
                else if (c == ')')
                {
                    if (open.Count > 0)
                    {
                        int opened = open.Pop();
                        if (i >= offset && opened <= offset && IsDefunAt(text, opened))
                        {
                            bestOpen = opened;   // 继续找更内层的
                        }
                    }
                }
            }
            if (bestOpen < 0)
            {
                // 括号没闭合时栈里还留着没弹出的 (，这种情况（正是"缺右括号"的文件）
                // 恰恰最需要"加 *error*"的修复建议，所以也要能认出来
                foreach (int opened in open)
                {
                    if (opened <= offset && IsDefunAt(text, opened))
                    {
                        bestOpen = opened;
                        break;
                    }
                }
            }
            if (bestOpen < 0)
            {
                return false;
            }
            defunStart = bestOpen;
            string[] parts = SplitDefunHead(text, bestOpen);
            name = parts != null ? parts[0] : "?";
            bodyStart = parts != null && parts.Length > 1 ? int.Parse(parts[1]) : bestOpen;
            int depth = 0;
            inString = false;
            for (int i = bestOpen; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (c == '\\')
                    {
                        i++;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    continue;
                }
                if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0)
                    {
                        defunEnd = i;
                        return true;
                    }
                }
            }
            defunEnd = text.Length;
            return true;
        }

        /// <summary>该左括号后面紧跟的是不是 defun。</summary>
        private static bool IsDefunAt(string text, int openIndex)
        {
            int i = openIndex + 1;
            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }
            if (i + 5 > text.Length)
            {
                return false;
            }
            return string.Compare(text, i, "defun", 0, 5, StringComparison.OrdinalIgnoreCase) == 0
                && (i + 5 >= text.Length || !IsLispSymbolChar(text[i + 5]));
        }

        /// <summary>返回 [函数名, 参数表之后的偏移]；解析不了返回 null。</summary>
        private static string[] SplitDefunHead(string text, int openIndex)
        {
            int i = openIndex + 1;
            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }
            i += 5;   // 跳过 defun
            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }
            int nameStart = i;
            while (i < text.Length && IsLispSymbolChar(text[i]))
            {
                i++;
            }
            if (i == nameStart)
            {
                return null;
            }
            string name = text.Substring(nameStart, i - nameStart);
            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }
            if (i >= text.Length || text[i] != '(')
            {
                return new[] { name, openIndex.ToString() };
            }
            // 跳过参数表的括号
            int depth = 0;
            for (; i < text.Length; i++)
            {
                if (text[i] == '(')
                {
                    depth++;
                }
                else if (text[i] == ')')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return new[] { name, (i + 1).ToString() };
                    }
                }
            }
            return new[] { name, openIndex.ToString() };
        }

        private static string WorkspaceSymbols(JsonElement parameters)
        {
            string query = GetString(parameters, "query") ?? string.Empty;
            List<LispFunctionDefinition> found = new List<LispFunctionDefinition>();
            foreach (LispFunctionDefinition definition in _index.AllDefinitions)
            {
                if (found.Count >= 200)
                {
                    break;
                }
                if (query.Length == 0 || definition.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    found.Add(definition);
                }
            }
            return Build(writer =>
            {
                writer.WriteStartArray();
                foreach (LispFunctionDefinition definition in found)
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", definition.Name);
                    writer.WriteNumber("kind", definition.IsCommand ? 6 : 12);
                    writer.WriteStartObject("location");
                    writer.WriteString("uri", UriFromPath(definition.FilePath));
                    writer.WritePropertyName("range");
                    WriteRange(writer, Math.Max(0, definition.Line - 1), Math.Max(0, definition.Column - 1),
                        Math.Max(0, definition.Line - 1), Math.Max(0, definition.Column));
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            });
        }

        // ------------------------------------------------------------------
        // 工具方法
        // ------------------------------------------------------------------

        private static bool IsDcl(Doc doc)
        {
            if (doc == null)
            {
                return false;
            }
            if (string.Equals(doc.LanguageId, "dcl", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (!string.IsNullOrEmpty(doc.Path)
                && string.Equals(System.IO.Path.GetExtension(doc.Path), ".dcl", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        private static Doc GetDoc(JsonElement parameters)
        {
            JsonElement textDocument;
            if (parameters.ValueKind != JsonValueKind.Object
                || !parameters.TryGetProperty("textDocument", out textDocument))
            {
                return null;
            }
            string uri = GetString(textDocument, "uri");
            Doc doc;
            if (uri != null && _docs.TryGetValue(uri, out doc))
            {
                return doc;
            }
            return uri == null ? null : new Doc { Uri = uri, Path = PathFromUri(uri) };
        }

        private static int OffsetOf(string text, JsonElement parameters)
        {
            JsonElement position;
            if (parameters.ValueKind != JsonValueKind.Object
                || !parameters.TryGetProperty("position", out position))
            {
                return text.Length;
            }
            int line = GetInt(position, "line");
            int character = GetInt(position, "character");
            return OffsetAt(text, line, character);
        }

        /// <summary>codeAction / rangeFormatting 这类请求带的是 range，取 range.start 当光标位置。</summary>
        private static int OffsetOfRange(string text, JsonElement parameters)
        {
            if (parameters.ValueKind != JsonValueKind.Object)
            {
                return text.Length;
            }
            JsonElement range;
            if (parameters.TryGetProperty("range", out range) && range.ValueKind == JsonValueKind.Object)
            {
                JsonElement start;
                if (range.TryGetProperty("start", out start))
                {
                    return OffsetAt(text, GetInt(start, "line"), GetInt(start, "character"));
                }
            }
            return OffsetOf(text, parameters);
        }

        internal static int OffsetAt(string text, int line, int character)        {
            if (line <= 0)
            {
                return Math.Min(character, text.Length);
            }
            int currentLine = 0;
            int offset = 0;
            while (offset < text.Length && currentLine < line)
            {
                if (text[offset] == '\n')
                {
                    currentLine++;
                }
                offset++;
            }
            if (currentLine < line)
            {
                return text.Length;
            }
            int lineEnd = text.IndexOf('\n', offset);
            if (lineEnd < 0)
            {
                lineEnd = text.Length;
            }
            if (lineEnd > offset && text[lineEnd - 1] == '\r')
            {
                lineEnd--;
            }
            return Math.Min(offset + Math.Max(0, character), lineEnd);
        }

        internal static int LineOf(string text, int offset)
        {
            int line = 0;
            for (int i = 0; i < offset && i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    line++;
                }
            }
            return line;
        }

        internal static int LineStart(string text, int offset)
        {
            int i = Math.Min(offset, text.Length) - 1;
            while (i >= 0 && text[i] != '\n')
            {
                i--;
            }
            return i + 1;
        }

        private static int LastLine(string text)
        {
            int line = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    line++;
                }
            }
            return line;
        }

        private static int LastLineLength(string text)
        {
            int index = text.LastIndexOf('\n');
            return index < 0 ? text.Length : text.Length - index - 1;
        }

        internal static string PrefixAt(string text, int offset, Func<char, bool> isSymbolChar)
        {
            int start = Math.Min(offset, text.Length);
            while (start > 0 && isSymbolChar(text[start - 1]))
            {
                start--;
            }
            return text.Substring(start, Math.Min(offset, text.Length) - start);
        }

        /// <summary>
        /// 取光标处**完整**的符号（向左、向右都扩到边界），并回传起始偏移。
        ///
        /// 只取前缀是不够用的：编辑器发来的位置大多落在标识符中间，取前缀会得到 "my-a"
        /// 这种半截名字，于是跳定义、查引用、重命名全部落空（补全才需要前缀）。
        /// </summary>
        internal static string SymbolAt(string text, int offset, Func<char, bool> isSymbolChar, out int start)
        {
            int limit = Math.Max(0, Math.Min(offset, text.Length));
            int begin = limit;
            while (begin > 0 && isSymbolChar(text[begin - 1]))
            {
                begin--;
            }
            int end = limit;
            while (end < text.Length && isSymbolChar(text[end]))
            {
                end++;
            }
            start = begin;
            return end > begin ? text.Substring(begin, end - begin) : string.Empty;
        }

        internal static bool IsLispSymbolChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == ':' || c == '*'
                || c == '+' || c == '/' || c == '=' || c == '<' || c == '>' || c == '?'
                || c == '!' || c == '.' || c == '$' || c == '&' || c == '%' || c == '@'
                || c == '~' || c == '^' || c == '\'';
        }

        private static string Trim(string text, int max)
        {
            return IdeTools.Trim(text, max);
        }

        private static string GetString(JsonElement element, string name)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            JsonElement value;
            if (!element.TryGetProperty(name, out value))
            {
                return null;
            }
            return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
        }

        private static int GetInt(JsonElement element, string name)
        {
            string text = GetString(element, name);
            int value;
            return text != null && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
                ? value : 0;
        }

        private static string Build(Action<Utf8JsonWriter> write)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, WriterOptions))
                {
                    write(writer);
                }
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private static void WriteRange(Utf8JsonWriter writer, int startLine, int startCharacter, int endLine, int endCharacter)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("start");
            writer.WriteStartObject();
            writer.WriteNumber("line", Math.Max(0, startLine));
            writer.WriteNumber("character", Math.Max(0, startCharacter));
            writer.WriteEndObject();
            writer.WritePropertyName("end");
            writer.WriteStartObject();
            writer.WriteNumber("line", Math.Max(0, endLine));
            writer.WriteNumber("character", Math.Max(0, endCharacter));
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        internal static string PathFromUri(string uri)
        {
            if (string.IsNullOrEmpty(uri))
            {
                return null;
            }
            try
            {
                if (uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                {
                    return new Uri(uri).LocalPath;
                }
            }
            catch
            {
                // 非标准 uri 时按原样处理
            }
            return uri;
        }

        internal static string UriFromPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }
            try
            {
                return new Uri(System.IO.Path.GetFullPath(path)).AbsoluteUri;
            }
            catch
            {
                return path.Replace('\\', '/');
            }
        }

        private static string Quote(string text)
        {
            return Build(writer => writer.WriteStringValue(text ?? string.Empty));
        }

        // ------------------------------------------------------------------
        // 帧读写
        // ------------------------------------------------------------------

        private static string ReadMessage()
        {
            string line;
            do
            {
                line = ReadLine();
                if (line == null)
                {
                    return null;
                }
            }
            while (line.Length == 0);

            if (!line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                // 有的客户端会用换行分隔；兼容一下
                return line;
            }
            int length;
            if (!int.TryParse(line.Substring("Content-Length:".Length).Trim(), out length) || length <= 0)
            {
                return null;
            }
            string header = ReadLine();
            while (!string.IsNullOrEmpty(header))
            {
                header = ReadLine();
            }
            byte[] buffer = new byte[length];
            int read = 0;
            while (read < length)
            {
                int n = _input.Read(buffer, read, length - read);
                if (n <= 0)
                {
                    return null;
                }
                read += n;
            }
            return Encoding.UTF8.GetString(buffer);
        }

        private static string ReadLine()
        {
            List<byte> bytes = new List<byte>(128);
            int value = _input.ReadByte();
            if (value < 0)
            {
                return null;
            }
            while (value >= 0 && value != '\n')
            {
                if (value != '\r')
                {
                    bytes.Add((byte)value);
                }
                if (bytes.Count > 8 * 1024 * 1024)
                {
                    break;
                }
                value = _input.ReadByte();
            }
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        private static void WriteResult(JsonElement id, string resultJson)
        {
            string idJson = id.ValueKind == JsonValueKind.Number || id.ValueKind == JsonValueKind.String
                ? id.GetRawText() : "null";
            WriteRaw("{\"jsonrpc\":\"2.0\",\"id\":" + idJson + ",\"result\":" + resultJson + "}");
        }

        private static void WriteError(JsonElement id, int code, string message)
        {
            string idJson = id.ValueKind == JsonValueKind.Number || id.ValueKind == JsonValueKind.String
                ? id.GetRawText() : "null";
            WriteRaw("{\"jsonrpc\":\"2.0\",\"id\":" + idJson + ",\"error\":{\"code\":" + code
                + ",\"message\":" + Quote(message) + "}}");
        }

        private static void SendNotification(string method, string paramsJson)
        {
            WriteRaw("{\"jsonrpc\":\"2.0\",\"method\":" + Quote(method) + ",\"params\":" + paramsJson + "}");
        }

        private static void WriteRaw(string json)
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            _output.Write("Content-Length: " + body.Length + "\r\n\r\n");
            _output.Flush();
            _output.BaseStream.Write(body, 0, body.Length);
            _output.BaseStream.Flush();
        }

        private static void Log(string message)
        {
            try
            {
                Console.Error.WriteLine("[freepress-lsp] " + message);
                Console.Error.Flush();
            }
            catch
            {
                // stderr 不可用时忽略
            }
        }
    }
}
