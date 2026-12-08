using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;

namespace FreePressIde.Ai
{
    /// <summary>
    /// 极简 MCP 服务器（stdio）。
    ///
    /// 只实现 AI 客户端实际会用的部分：initialize / tools/list / tools/call /
    /// resources/list / resources/read / ping。没有引入官方 SDK —— 依赖越少，
    /// 越不容易和 WPF 的运行时打架。
    ///
    /// 帧格式同时兼容两种：
    ///   · 新规范：一行一个 JSON（换行分隔）
    ///   · 老实现：Content-Length: N + 空行 + N 字节
    /// 回复沿用请求用过的格式，客户端不会因为格式不一致卡住。
    /// </summary>
    public static class McpServer
    {
        private const string ServerName = "freepress-ide";
        private const string ServerVersion = "1.0.0";
        private const string DefaultProtocol = "2024-11-05";

        private static Stream _input;
        private static StreamWriter _output;
        private static bool _useContentLength;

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
            if (!string.IsNullOrEmpty(workspaceRoot))
            {
                IdeToolRegistry.WorkspaceRoot = workspaceRoot;
            }
            _input = input ?? Console.OpenStandardInput();
            _output = output ?? new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false))
            {
                AutoFlush = true
            };
            Log("MCP 服务器启动，工作区=" + IdeToolRegistry.WorkspaceRoot + "，工具 "
                + IdeToolRegistry.All.Count + " 个");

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
                                HandleMessage(item);
                            }
                        }
                        else
                        {
                            HandleMessage(root);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log("消息处理失败: " + ex.Message);
                    WriteError(null, -32700, "解析失败: " + ex.Message);
                }
            }
            Log("MCP 服务器退出");
            return 0;
        }

        // ------------------------------------------------------------------
        // 消息分发
        // ------------------------------------------------------------------

        private static void HandleMessage(JsonElement message)
        {
            string method = null;
            JsonElement id = default(JsonElement);
            bool hasId = false;
            JsonElement parameters = default(JsonElement);
            bool hasParams = false;

            if (message.ValueKind != JsonValueKind.Object)
            {
                return;
            }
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
                return;   // 客户端对我们请求的应答，本服务器不发请求，忽略
            }

            // 通知：没有 id，不回包
            if (method.StartsWith("notifications/", StringComparison.Ordinal))
            {
                return;
            }

            try
            {
                switch (method)
                {
                    case "initialize":
                        WriteResult(id, BuildInitialize(hasParams ? parameters : default(JsonElement)));
                        return;
                    case "ping":
                        WriteResult(id, "{}");
                        return;
                    case "tools/list":
                        WriteResult(id, "{\"tools\":" + IdeToolRegistry.BuildToolsJson(false) + "}");
                        return;
                    case "tools/call":
                        WriteResult(id, HandleToolCall(parameters));
                        return;
                    case "resources/list":
                        WriteResult(id, BuildResourceList());
                        return;
                    case "resources/read":
                        WriteResult(id, HandleResourceRead(parameters));
                        return;
                    case "resources/templates/list":
                        WriteResult(id, "{\"resourceTemplates\":[]}");
                        return;
                    case "prompts/list":
                        WriteResult(id, BuildPromptList());
                        return;
                    case "prompts/get":
                        WriteResult(id, BuildPromptGet(parameters));
                        return;
                    case "logging/setLevel":
                        WriteResult(id, "{}");
                        return;
                    case "shutdown":
                        WriteResult(id, "{}");
                        return;
                    default:
                        WriteError(hasId ? (object)id : null, -32601, "不认识的方法: " + method);
                        return;
                }
            }
            catch (Exception ex)
            {
                Log("处理 " + method + " 失败: " + ex);
                WriteError(hasId ? (object)id : null, -32603, ex.Message);
            }
        }

        private static string BuildInitialize(JsonElement parameters)
        {
            string protocol = DefaultProtocol;
            if (parameters.ValueKind == JsonValueKind.Object)
            {
                JsonElement value;
                if (parameters.TryGetProperty("protocolVersion", out value) && value.ValueKind == JsonValueKind.String)
                {
                    protocol = value.GetString();
                }
                if (parameters.TryGetProperty("rootUri", out value))
                {
                    Log("客户端 rootUri=" + value);
                }
            }
            return "{\"protocolVersion\":\"" + protocol + "\","
                + "\"capabilities\":{\"tools\":{\"listChanged\":false},"
                + "\"resources\":{\"subscribe\":false,\"listChanged\":false},"
                + "\"prompts\":{\"listChanged\":false},"
                + "\"logging\":{}},"
                + "\"serverInfo\":{\"name\":\"" + ServerName + "\",\"version\":\"" + ServerVersion + "\"},"
                + "\"instructions\":\"FreePress IDE 的 AutoLISP / DCL / Git 能力。先用 ide_ping 确认，再用 ide_lisp_check / "
                + "ide_dcl_parse / ide_dcl_render / ide_git_status 等工具。DCL 可以直接渲染成 PNG 看效果；"
                + "prompts/list 里是本工程的技能（可复用提示词），选中后会带上当前文件与选中内容。\"}";
        }

        private static string HandleToolCall(JsonElement parameters)
        {
            string name = null;
            JsonElement arguments = default(JsonElement);
            if (parameters.ValueKind == JsonValueKind.Object)
            {
                JsonElement value;
                if (parameters.TryGetProperty("name", out value) && value.ValueKind == JsonValueKind.String)
                {
                    name = value.GetString();
                }
                if (parameters.TryGetProperty("arguments", out value))
                {
                    arguments = value;
                }
            }
            if (string.IsNullOrEmpty(name))
            {
                return ErrorContent("缺少工具名 name");
            }
            IdeToolResult result = IdeToolRegistry.Invoke(name, arguments);
            return Content(result.Text, result.IsError);
        }

        private static string Content(string text, bool isError)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, WriterOptions))
                {
                    writer.WriteStartObject();
                    writer.WriteStartArray("content");
                    writer.WriteStartObject();
                    writer.WriteString("type", "text");
                    writer.WriteString("text", text ?? string.Empty);
                    writer.WriteEndObject();
                    writer.WriteEndArray();
                    writer.WriteBoolean("isError", isError);
                    writer.WriteEndObject();
                }
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private static string ErrorContent(string text)
        {
            return Content(text, true);
        }

        /// <summary>
        /// 技能 → MCP prompts。这是 MCP 里"可复用工作流"的标准位置：
        /// 客户端（Claude Desktop 的斜杠命令、Cursor 的 @ 命令）读 prompts/list 后，
        /// 用户点一下就把技能连同本工程的上下文发过来，不用自己记提示词。
        /// </summary>
        private static string BuildPromptList()
        {
            using (MemoryStream stream = new MemoryStream())
            {
                using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, WriterOptions))
                {
                    writer.WriteStartObject();
                    writer.WriteStartArray("prompts");
                    foreach (Skill skill in SkillLibrary.All())
                    {
                        writer.WriteStartObject();
                        writer.WriteString("name", skill.Name);
                        writer.WriteString("description", skill.Description ?? string.Empty);
                        writer.WriteStartArray("arguments");
                        writer.WriteStartObject();
                        writer.WriteString("name", "args");
                        writer.WriteString("description", "本次的具体要求（例如要改哪个命令、加什么功能）");
                        writer.WriteBoolean("required", false);
                        writer.WriteEndObject();
                        writer.WriteEndArray();
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private static string BuildPromptGet(JsonElement parameters)
        {
            string name = null;
            string arguments = string.Empty;
            if (parameters.ValueKind == JsonValueKind.Object)
            {
                JsonElement value;
                if (parameters.TryGetProperty("name", out value) && value.ValueKind == JsonValueKind.String)
                {
                    name = value.GetString();
                }
                if (parameters.TryGetProperty("arguments", out value) && value.ValueKind == JsonValueKind.Object)
                {
                    JsonElement arg;
                    if (value.TryGetProperty("args", out arg) && arg.ValueKind == JsonValueKind.String)
                    {
                        arguments = arg.GetString();
                    }
                }
            }
            Skill skill = SkillLibrary.Find(name);
            if (skill == null)
            {
                return "{\"description\":\"没有这个技能\",\"messages\":[]}";
            }
            string text = SkillLibrary.Render(skill, arguments,
                IdeToolRegistry.GetActiveFile != null ? IdeToolRegistry.GetActiveFile() : null,
                IdeToolRegistry.GetSelection != null ? IdeToolRegistry.GetSelection() : null,
                IdeToolRegistry.WorkspaceRoot);
            using (MemoryStream stream = new MemoryStream())
            {
                using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, WriterOptions))
                {
                    writer.WriteStartObject();
                    writer.WriteString("description", skill.Description ?? string.Empty);
                    writer.WriteStartArray("messages");
                    writer.WriteStartObject();
                    writer.WriteString("role", "user");
                    writer.WriteStartObject("content");
                    writer.WriteString("type", "text");
                    writer.WriteString("text", text);
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private static string BuildResourceList()
        {
            return "{\"resources\":["
                + Resource("freepress://help/mcp", "FreePress AI 接入说明", "MCP / LSP / CLI 三种入口与工具分工") + ","
                + Resource("freepress://workspace/info", "当前工作区", "工作区根目录与工程识别结果") + ","
                + Resource("freepress://dcl/templates", "DCL 模板清单", "内置对话框骨架与源码")
                + "]}";
        }

        private static string Resource(string uri, string name, string description)
        {
            return "{\"uri\":\"" + uri + "\",\"name\":\"" + name + "\",\"description\":\"" + description
                + "\",\"mimeType\":\"text/plain\"}";
        }

        private static string HandleResourceRead(JsonElement parameters)
        {
            string uri = null;
            if (parameters.ValueKind == JsonValueKind.Object)
            {
                JsonElement value;
                if (parameters.TryGetProperty("uri", out value) && value.ValueKind == JsonValueKind.String)
                {
                    uri = value.GetString();
                }
            }
            string text;
            switch (uri)
            {
                case "freepress://help/mcp":
                    text = IdeTools.HelpText();
                    break;
                case "freepress://workspace/info":
                    string error;
                    Project.IdeProjectInfo info = Project.IdeProjectInfo.Detect(IdeToolRegistry.WorkspaceRoot, out error);
                    text = info != null ? info.Describe() : ("无法识别工作区: " + (error ?? IdeToolRegistry.WorkspaceRoot));
                    break;
                case "freepress://dcl/templates":
                    {
                        StringBuilder sb = new StringBuilder();
                        IList<Dcl.DclTemplates.Template> templates = Dcl.DclTemplates.All();
                        for (int i = 0; i < templates.Count; i++)
                        {
                            sb.Append("==== ").Append(templates[i].Name).Append(" · ")
                              .Append(templates[i].Description).AppendLine(" ====");
                            sb.AppendLine(templates[i].Source);
                        }
                        text = sb.ToString();
                    }
                    break;
                default:
                    return "{\"contents\":[]}";
            }
            using (MemoryStream stream = new MemoryStream())
            {
                using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, WriterOptions))
                {
                    writer.WriteStartObject();
                    writer.WriteStartArray("contents");
                    writer.WriteStartObject();
                    writer.WriteString("uri", uri);
                    writer.WriteString("mimeType", "text/plain");
                    writer.WriteString("text", text);
                    writer.WriteEndObject();
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        // ------------------------------------------------------------------
        // 帧读写
        // ------------------------------------------------------------------

        private static string ReadMessage()
        {
            while (true)
            {
                string line = ReadLine();
                if (line == null)
                {
                    return null;
                }
                if (line.Length == 0)
                {
                    continue;
                }
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    int length;
                    if (!int.TryParse(line.Substring("Content-Length:".Length).Trim(), out length) || length <= 0)
                    {
                        continue;
                    }
                    string header = ReadLine();
                    while (!string.IsNullOrEmpty(header))
                    {
                        header = ReadLine();
                    }
                    _useContentLength = true;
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
                return line;
            }
        }

        private static string ReadLine()
        {
            List<byte> bytes = new List<byte>(128);
            int value = _input.ReadByte();
            if (value < 0)
            {
                return null;
            }
            while (value >= 0)
            {
                if (value == '\n')
                {
                    break;
                }
                if (value != '\r')
                {
                    bytes.Add((byte)value);
                }
                if (bytes.Count > 8 * 1024 * 1024)
                {
                    break;   // 防御：单行超过 8MB 视为异常
                }
                value = _input.ReadByte();
            }
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        private static void WriteResult(JsonElement id, string resultJson)
        {
            WriteRaw("{\"jsonrpc\":\"2.0\",\"id\":" + IdJson(id) + ",\"result\":" + resultJson + "}");
        }

        private static void WriteError(object id, int code, string message)
        {
            string idJson = id == null ? "null" : IdJson((JsonElement)id);
            WriteRaw("{\"jsonrpc\":\"2.0\",\"id\":" + idJson + ",\"error\":{\"code\":" + code
                + ",\"message\":" + Quote(message) + "}}");
        }

        private static string IdJson(JsonElement id)
        {
            if (id.ValueKind == JsonValueKind.Number || id.ValueKind == JsonValueKind.String
                || id.ValueKind == JsonValueKind.True || id.ValueKind == JsonValueKind.False)
            {
                return id.GetRawText();
            }
            return "null";
        }

        private static string Quote(string text)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, WriterOptions))
                {
                    writer.WriteStringValue(text ?? string.Empty);
                }
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private static void WriteRaw(string json)
        {
            if (_useContentLength)
            {
                byte[] body = Encoding.UTF8.GetBytes(json);
                _output.Write("Content-Length: " + body.Length + "\r\n\r\n");
                _output.Flush();
                _output.BaseStream.Write(body, 0, body.Length);
                _output.BaseStream.Flush();
                return;
            }
            _output.Write(json);
            _output.Write('\n');
            _output.Flush();
        }

        private static void Log(string message)
        {
            try
            {
                Console.Error.WriteLine("[freepress-mcp] " + message);
                Console.Error.Flush();
            }
            catch
            {
                // stderr 不可用时忽略（绝不影响 stdout 协议流）
            }
        }
    }
}
