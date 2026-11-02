using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FreePressIde.Ai
{
    /// <summary>
    /// 本地 HTTP JSON API：把 IDE 的全部能力暴露给"任何会发 HTTP 的软件"。
    ///
    /// 为什么在 MCP / LSP / CLI 之外还要这一层：
    ///   · MCP 只服务 AI 客户端（Claude/Cursor），LSP 只服务编辑器；
    ///   · CAD 插件（.NET/COM）、Python 脚本、Unity/Revit 侧工具、网页前端，最容易接的是 HTTP；
    ///   · VBA/VBScript 里发 JSON-RPC over stdio 很痛苦，但 WinHttp.WinHttpRequest 很轻松。
    ///
    /// 默认只监听回环地址（127.0.0.1 / localhost），要跨机访问必须显式给 --token。
    /// 所有能力都不新写一遍实现，全部转发到 IdeToolRegistry，保证与 MCP/CLI/面板一致。
    ///
    ///   GET    /                     能力索引（人看的）
    ///   GET    /health               健康检查
    ///   GET    /openapi.json         OpenAPI 3.0 描述（给代码生成/网关用）
    ///   GET    /tools                工具清单 + JSON Schema
    ///   POST   /tools/{name}         调任意工具，body 就是工具参数
    ///   POST   /chat                 对话（带工具调用回环），body={messages:[{role,content}],useTools?,system?}
    ///   GET    /skills               技能清单
    ///   GET    /skills/{name}        技能全文
    ///   POST   /skills               新建技能 {name,description,body,tools,scope,overwrite}
    ///   POST   /skills/{name}/apply  套用技能渲染提示词 {args?,file?}
    ///   DELETE /skills/{name}        删除技能
    ///   POST   /lsp/diagnostics      对一段代码/AutoLISP 或 DCL 做检查
    ///   POST   /dcl/render           DCL 渲染成 PNG，返回路径
    /// </summary>
    public static class ApiServer
    {
        private const string ServerName = "freepress-ide-api";
        private const string ServerVersion = "1.0.0";

        private static string _token;
        private static int _port;
        private static readonly JsonWriterOptions WriterOptions = new JsonWriterOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static int Run(string workspaceRoot, int port, string token)
        {
            if (!string.IsNullOrEmpty(workspaceRoot))
            {
                IdeToolRegistry.WorkspaceRoot = workspaceRoot;
            }
            _token = token;
            _port = port;
            string[] prefixes = new[]
            {
                "http://127.0.0.1:" + port + "/",
                "http://localhost:" + port + "/"
            };
            HttpListener listener = new HttpListener();
            foreach (string prefix in prefixes)
            {
                listener.Prefixes.Add(prefix);
            }
            try
            {
                listener.Start();
            }
            catch (Exception ex)
            {
                Log("启动失败（端口 " + port + "）：" + ex.Message
                    + "\n  可能被占用，或需要换端口：--api 8899");
                return 2;
            }
            Log("HTTP API 已启动：http://127.0.0.1:" + port + "/  工作区=" + IdeToolRegistry.WorkspaceRoot
                + "  工具=" + IdeToolRegistry.All.Count + "  技能=" + SkillLibrary.All().Count
                + (string.IsNullOrEmpty(token) ? "  （仅回环，无令牌）" : "  （需要 X-Api-Token）"));

            while (listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = listener.GetContext();
                }
                catch (Exception)
                {
                    break;   // Stop() 之后 GetContext 会抛，正常退出路径
                }
                try
                {
                    Handle(context);
                }
                catch (Exception ex)
                {
                    Log("请求处理失败: " + ex);
                    TryWrite(context, 500, Json(new { ok = false, error = ex.Message }));
                }
                finally
                {
                    try { context.Response.Close(); } catch { }
                }
            }
            return 0;
        }

        public static void Stop(HttpListener listener)
        {
            if (listener != null)
            {
                try { listener.Stop(); } catch { }
            }
        }

        // ------------------------------------------------------------------
        // 路由
        // ------------------------------------------------------------------

        private static void Handle(HttpListenerContext context)
        {
            HttpListenerRequest request = context.Request;
            string method = request.HttpMethod.ToUpperInvariant();
            string path = (request.Url != null ? request.Url.AbsolutePath : "/").TrimEnd('/');
            if (path.Length == 0)
            {
                path = "/";
            }

            if (method == "OPTIONS")
            {
                Write(context, 204, string.Empty, "text/plain");
                return;
            }
            if (!Authorized(request))
            {
                Write(context, 401, Json(new { ok = false, error = "缺少或错误的 X-Api-Token" }));
                return;
            }

            if (path == "/" && method == "GET")
            {
                Write(context, 200, Json(new
                {
                    name = ServerName,
                    version = ServerVersion,
                    workspace = IdeToolRegistry.WorkspaceRoot,
                    tools = IdeToolRegistry.All.Count,
                    skills = SkillLibrary.All().Count,
                    routes = new[]
                    {
                        "GET /health", "GET /tools", "POST /tools/{name}",
                        "POST /chat", "GET /skills", "GET /skills/{name}",
                        "POST /skills", "POST /skills/{name}/apply", "DELETE /skills/{name}",
                        "POST /lsp/diagnostics", "POST /dcl/render", "GET /openapi.json"
                    }
                }));
                return;
            }
            if ((path == "/health" || path == "/ping") && method == "GET")
            {
                Write(context, 200, Json(new
                {
                    ok = true,
                    workspace = IdeToolRegistry.WorkspaceRoot,
                    tools = IdeToolRegistry.All.Count,
                    skills = SkillLibrary.All().Count,
                    time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                }));
                return;
            }
            if (path == "/openapi.json" && method == "GET")
            {
                Write(context, 200, OpenApi());
                return;
            }
            if (path == "/tools" && method == "GET")
            {
                Write(context, 200, IdeToolRegistry.BuildToolsJson(false));
                return;
            }
            if (path.StartsWith("/tools/", StringComparison.Ordinal) && method == "POST")
            {
                string name = Uri.UnescapeDataString(path.Substring("/tools/".Length));
                string body = ReadBody(request);
                using (JsonDocument document = AiAgent.ParseArguments(body))
                {
                    IdeToolResult result = IdeToolRegistry.Invoke(name, document.RootElement);
                    Write(context, result.IsError ? 400 : 200, Json(new
                    {
                        ok = !result.IsError,
                        tool = name,
                        text = result.Text
                    }));
                }
                return;
            }
            if (path == "/chat" && method == "POST")
            {
                HandleChat(context, ReadBody(request));
                return;
            }
            if (path == "/skills" && method == "GET")
            {
                Write(context, 200, Json(SkillLibrary.All().Select(s => new
                {
                    name = s.Name,
                    description = s.Description,
                    tools = s.Tools,
                    scope = s.Scope
                }).ToList()));
                return;
            }
            if (path == "/skills" && method == "POST")
            {
                using (JsonDocument document = AiAgent.ParseArguments(ReadBody(request)))
                {
                    JsonElement root = document.RootElement;
                    string message = SkillLibrary.Create(
                        IdeTools.Str(root, "name", null),
                        IdeTools.Str(root, "description", null),
                        IdeTools.Str(root, "body", null),
                        IdeTools.Str(root, "tools", null),
                        IdeTools.Str(root, "scope", "工程"),
                        IdeTools.Bool(root, "overwrite", false));
                    bool ok = message.StartsWith("已创建", StringComparison.Ordinal);
                    Write(context, ok ? 200 : 400, Json(new { ok = ok, message = message }));
                }
                return;
            }
            if (path.StartsWith("/skills/", StringComparison.Ordinal) && method == "GET")
            {
                string name = Uri.UnescapeDataString(path.Substring("/skills/".Length));
                Skill skill = SkillLibrary.Find(name);
                if (skill == null)
                {
                    Write(context, 404, Json(new { ok = false, error = "没有这个技能: " + name }));
                    return;
                }
                Write(context, 200, SkillLibrary.ToJson(skill, true));
                return;
            }
            if (path.StartsWith("/skills/", StringComparison.Ordinal) && method == "DELETE")
            {
                string name = Uri.UnescapeDataString(path.Substring("/skills/".Length));
                string message = SkillLibrary.Delete(name);
                bool ok = message.StartsWith("已删除", StringComparison.Ordinal);
                Write(context, ok ? 200 : 400, Json(new { ok = ok, message = message }));
                return;
            }
            if (path.EndsWith("/apply", StringComparison.Ordinal) && path.StartsWith("/skills/", StringComparison.Ordinal)
                && method == "POST")
            {
                string name = Uri.UnescapeDataString(path.Substring("/skills/".Length, path.Length - "/skills/".Length - "/apply".Length));
                Skill skill = SkillLibrary.Find(name);
                if (skill == null)
                {
                    Write(context, 404, Json(new { ok = false, error = "没有这个技能: " + name }));
                    return;
                }
                using (JsonDocument document = AiAgent.ParseArguments(ReadBody(request)))
                {
                    JsonElement root = document.RootElement;
                    string file = IdeTools.Str(root, "file", null);
                    if (!string.IsNullOrEmpty(file))
                    {
                        file = IdeToolRegistry.ResolvePath(file);
                    }
                    string text = SkillLibrary.Render(skill, IdeTools.Str(root, "args", null), file,
                        IdeTools.Str(root, "selection", null), IdeToolRegistry.WorkspaceRoot);
                    Write(context, 200, Json(new { ok = true, name = skill.Name, prompt = text }));
                }
                return;
            }
            if (path == "/lsp/diagnostics" && method == "POST")
            {
                using (JsonDocument document = AiAgent.ParseArguments(ReadBody(request)))
                {
                    JsonElement root = document.RootElement;
                    string file = IdeTools.Str(root, "file", null);
                    bool isDcl = file != null && file.EndsWith(".dcl", StringComparison.OrdinalIgnoreCase);
                    string tool = isDcl ? "ide_dcl_parse" : "ide_lisp_check";
                    IdeToolResult result = IdeToolRegistry.Invoke(tool, root);
                    Write(context, result.IsError ? 400 : 200, Json(new
                    {
                        ok = !result.IsError,
                        tool = tool,
                        text = result.Text
                    }));
                }
                return;
            }
            if (path == "/dcl/render" && method == "POST")
            {
                using (JsonDocument document = AiAgent.ParseArguments(ReadBody(request)))
                {
                    IdeToolResult result = IdeToolRegistry.Invoke("ide_dcl_render", document.RootElement);
                    Write(context, result.IsError ? 400 : 200, Json(new
                    {
                        ok = !result.IsError,
                        text = result.Text
                    }));
                }
                return;
            }

            Write(context, 404, Json(new { ok = false, error = "没有这个路由: " + method + " " + path }));
        }

        private static void HandleChat(HttpListenerContext context, string body)
        {
            string useToolsRaw = null;
            string system = null;
            List<AiMessage> history = new List<AiMessage>();
            using (JsonDocument document = AiAgent.ParseArguments(body))
            {
                JsonElement root = document.RootElement;
                system = IdeTools.Str(root, "system", null);
                JsonElement flag;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("useTools", out flag))
                {
                    useToolsRaw = flag.ValueKind == JsonValueKind.True ? "true" : "false";
                }
                JsonElement messages;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("messages", out messages)
                    && messages.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in messages.EnumerateArray())
                    {
                        string role = IdeTools.Str(item, "role", "user");
                        string content = IdeTools.Str(item, "content", string.Empty);
                        if (string.Equals(role, "system", StringComparison.OrdinalIgnoreCase))
                        {
                            history.Add(AiMessage.System(content));
                        }
                        else if (string.Equals(role, "assistant", StringComparison.OrdinalIgnoreCase))
                        {
                            history.Add(AiMessage.Assistant(content, null));
                        }
                        else
                        {
                            history.Add(AiMessage.User(content));
                        }
                    }
                }
            }
            if (history.Count == 0)
            {
                Write(context, 400, Json(new { ok = false, error = "messages 不能为空" }));
                return;
            }

            AiSettings settings = AiSettings.Load();
            if (!settings.IsConfigured)
            {
                // 提前拦一下：否则会走到网络层，报出来的是一句让人摸不着头脑的代理错误
                Write(context, 400, Json(new
                {
                    ok = false,
                    error = "未配置 AI 服务。请在 ~/.freepress/ai.json 里填 endpoint / model（本地模型可不填 apiKey），"
                        + "或在 IDE 里点「设置」。工具类接口（/tools/*、/lsp/diagnostics、/dcl/render）不需要 Key。"
                }));
                return;
            }
            bool useTools = useToolsRaw != "false" && settings.UseTools;
            if (string.IsNullOrEmpty(system))
            {
                system = settings.SystemPrompt + "\n当前工作区: " + IdeToolRegistry.WorkspaceRoot
                    + "\n活动文件: " + (IdeToolRegistry.GetActiveFile != null
                        ? (IdeToolRegistry.GetActiveFile() ?? "（无）") : "（无，通过 HTTP 调用）");
            }

            AiTurnResult turn;
            try
            {
                // 同步等待：HttpListener 的每个请求本来就在独立线程上，这里不做长连接/流式，
                // 调用方拿到完整 JSON 更好用（需要流式的话走 MCP 或面板）。
                turn = AiAgent.RunAsync(settings, history, useTools, system, null, CancellationToken.None)
                    .GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Write(context, 500, Json(new { ok = false, error = ex.Message }));
                return;
            }
            if (!turn.Ok)
            {
                Write(context, 400, Json(new { ok = false, error = turn.Error }));
                return;
            }
            Write(context, 200, "{\"ok\":true,\"reply\":" + JsonSerializer.Serialize(turn.Content ?? string.Empty)
                + ",\"finishReason\":" + JsonSerializer.Serialize(turn.FinishReason ?? string.Empty)
                + ",\"tools\":" + AiAgent.TracesJson(turn.Tools) + "}");
        }

        // ------------------------------------------------------------------
        // OpenAPI
        // ------------------------------------------------------------------

        private static string OpenApi()
        {
            using (MemoryStream stream = new MemoryStream())
            {
                using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, WriterOptions))
                {
                    writer.WriteStartObject();
                    writer.WriteString("openapi", "3.0.3");
                    writer.WriteStartObject("info");
                    writer.WriteString("title", "FreePress IDE API");
                    writer.WriteString("version", ServerVersion);
                    writer.WriteString("description",
                        "AutoLISP / DCL / C#.NET 工程能力：工具调用、对话（带工具回环）、技能、检查。"
                        + "所有工具都等价于 MCP tools/list 里的那一批。");
                    writer.WriteEndObject();
                    writer.WriteStartArray("servers");
                    writer.WriteStartObject();
                    writer.WriteString("url", "http://127.0.0.1:" + _port);
                    writer.WriteEndObject();
                    writer.WriteEndArray();
                    writer.WriteStartObject("paths");
                    Route(writer, "/health", "get", "健康检查", false);
                    Route(writer, "/tools", "get", "工具清单（含 JSON Schema）", false);
                    Route(writer, "/tools/{name}", "post", "调用工具，body 为参数对象", true);
                    Route(writer, "/chat", "post", "对话；body={messages:[{role,content}],useTools?,system?}", true);
                    Route(writer, "/skills", "get", "技能清单", false);
                    Route(writer, "/skills", "post", "新建技能", true);
                    Route(writer, "/skills/{name}", "get", "技能全文", false);
                    Route(writer, "/skills/{name}", "delete", "删除技能", false);
                    Route(writer, "/skills/{name}/apply", "post", "套用技能渲染提示词", true);
                    Route(writer, "/lsp/diagnostics", "post", "检查 AutoLISP 或 DCL", true);
                    Route(writer, "/dcl/render", "post", "DCL 渲染 PNG", true);
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                }
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private static void Route(Utf8JsonWriter writer, string path, string method, string summary, bool hasBody)
        {
            writer.WriteStartObject(path);
            writer.WriteStartObject(method);
            writer.WriteString("summary", summary);
            writer.WriteStartArray("responses");
            writer.WriteStartObject();
            writer.WriteString("200", "OK");
            writer.WriteEndObject();
            writer.WriteEndArray();
            if (hasBody)
            {
                writer.WriteStartObject("requestBody");
                writer.WriteBoolean("required", true);
                writer.WriteStartObject("content");
                writer.WriteStartObject("application/json");
                writer.WriteStartObject("schema");
                writer.WriteString("type", "object");
                writer.WriteEndObject();
                writer.WriteEndObject();
                writer.WriteEndObject();
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        // ------------------------------------------------------------------
        // HTTP 小工具
        // ------------------------------------------------------------------

        private static bool Authorized(HttpListenerRequest request)
        {
            if (string.IsNullOrEmpty(_token))
            {
                return true;
            }
            string given = request.Headers["X-Api-Token"];
            if (string.IsNullOrEmpty(given))
            {
                string auth = request.Headers["Authorization"];
                if (!string.IsNullOrEmpty(auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                {
                    given = auth.Substring("Bearer ".Length).Trim();
                }
            }
            return string.Equals(given, _token, StringComparison.Ordinal);
        }

        private static string ReadBody(HttpListenerRequest request)
        {
            if (!request.HasEntityBody)
            {
                return "{}";
            }
            try
            {
                using (Stream stream = request.InputStream)
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    return reader.ReadToEnd();
                }
            }
            catch
            {
                return "{}";
            }
        }

        private static string Json(object value)
        {
            return JsonSerializer.Serialize(value, IdeTools.JsonOut);
        }

        private static void Write(HttpListenerContext context, int status, string body, string contentType = "application/json; charset=utf-8")
        {
            try
            {
                HttpListenerResponse response = context.Response;
                response.StatusCode = status;
                response.ContentType = contentType;
                response.Headers["Access-Control-Allow-Origin"] = "*";
                response.Headers["Access-Control-Allow-Headers"] = "Content-Type, X-Api-Token, Authorization";
                response.Headers["Access-Control-Allow-Methods"] = "GET, POST, DELETE, OPTIONS";
                response.Headers["Cache-Control"] = "no-store";
                byte[] bytes = Encoding.UTF8.GetBytes(body ?? string.Empty);
                response.ContentLength64 = bytes.Length;
                if (bytes.Length > 0)
                {
                    response.OutputStream.Write(bytes, 0, bytes.Length);
                }
            }
            catch
            {
                // 客户端断开就忽略
            }
        }

        private static void TryWrite(HttpListenerContext context, int status, string body)
        {
            Write(context, status, body);
        }

        private static void Log(string message)
        {
            try
            {
                Console.Error.WriteLine("[freepress-api] " + message);
                Console.Error.Flush();
            }
            catch
            {
                // stderr 不可用就静默
            }
        }
    }
}
