using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FreePressIde.Ai
{
    public sealed class AiToolCall
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string Arguments = "{}";

        public override string ToString()
        {
            return Name + "(" + Arguments + ")";
        }
    }

    public sealed class AiMessage
    {
        public string Role = "user";
        public string Content = string.Empty;
        public string ToolCallId;
        public List<AiToolCall> ToolCalls;

        public static AiMessage System(string text)
        {
            return new AiMessage { Role = "system", Content = text };
        }

        public static AiMessage User(string text)
        {
            return new AiMessage { Role = "user", Content = text };
        }

        public static AiMessage Tool(string toolCallId, string name, string text)
        {
            return new AiMessage { Role = "tool", Content = text, ToolCallId = toolCallId };
        }

        public static AiMessage Assistant(string text, List<AiToolCall> calls)
        {
            return new AiMessage { Role = "assistant", Content = text ?? string.Empty, ToolCalls = calls };
        }
    }

    public sealed class AiReply
    {
        public string Content = string.Empty;
        public List<AiToolCall> ToolCalls = new List<AiToolCall>();
        public string Error;
        public string FinishReason = string.Empty;

        public bool Ok
        {
            get { return Error == null; }
        }
    }

    /// <summary>
    /// OpenAI 兼容的 chat/completions 客户端（流式 + function calling）。
    ///
    /// 只依赖 System.Net.Http，不引第三方 SDK —— 好处是 DeepSeek / Moonshot / 通义 /
    /// Ollama / LM Studio 这些"兼容 OpenAI"的服务都能直接用，换个 endpoint 就行。
    /// </summary>
    public static class OpenAiClient
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };

        private static readonly JsonWriterOptions WriterOptions = new JsonWriterOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static async Task<AiReply> CompleteAsync(AiSettings settings, IList<AiMessage> messages,
            bool useTools, Action<string> onDelta, CancellationToken cancellation)
        {
            AiReply reply = new AiReply();
            if (settings == null)
            {
                reply.Error = "没有配置 AI 服务。请点「设置」填写 endpoint / apiKey / model。";
                return reply;
            }
            if (string.IsNullOrEmpty(settings.Endpoint))
            {
                reply.Error = "没有配置 endpoint。";
                return reply;
            }

            string body = BuildRequest(settings, messages, useTools);
            using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, settings.ChatUrl))
            {
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
                if (!string.IsNullOrEmpty(settings.ApiKey))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
                }

                HttpResponseMessage response;
                try
                {
                    response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation)
                        .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    reply.Error = "请求失败: " + ex.Message + "\n（检查网络/endpoint；本地模型确认服务已启动）";
                    return reply;
                }

                using (response)
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        string errorBody;
                        try
                        {
                            errorBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        }
                        catch
                        {
                            errorBody = string.Empty;
                        }
                        reply.Error = "HTTP " + (int)response.StatusCode + " " + response.ReasonPhrase
                            + (string.IsNullOrEmpty(errorBody) ? string.Empty : "\n" + Trim(errorBody, 800));
                        return reply;
                    }

                    using (Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        Dictionary<int, AiToolCall> toolCalls = new Dictionary<int, AiToolCall>();
                        StringBuilder content = new StringBuilder();
                        string line;
                        while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            if (line.Length == 0)
                            {
                                continue;
                            }
                            if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                            {
                                // 有的服务会先吐注释帧（: keep-alive）或纯 JSON（非流式）
                                if (line.TrimStart().StartsWith("{", StringComparison.Ordinal))
                                {
                                    ParseNonStreaming(line, reply, content);
                                }
                                continue;
                            }
                            string payload = line.Substring(5).Trim();
                            if (payload == "[DONE]")
                            {
                                break;
                            }
                            if (payload.Length == 0)
                            {
                                continue;
                            }
                            try
                            {
                                using (JsonDocument document = JsonDocument.Parse(payload))
                                {
                                    JsonElement root = document.RootElement;
                                    JsonElement choices;
                                    if (!root.TryGetProperty("choices", out choices) || choices.ValueKind != JsonValueKind.Array
                                        || choices.GetArrayLength() == 0)
                                    {
                                        continue;
                                    }
                                    JsonElement choice = choices[0];
                                    JsonElement finish;
                                    if (choice.TryGetProperty("finish_reason", out finish)
                                        && finish.ValueKind == JsonValueKind.String)
                                    {
                                        reply.FinishReason = finish.GetString() ?? string.Empty;
                                    }
                                    JsonElement delta;
                                    if (choice.TryGetProperty("delta", out delta) && delta.ValueKind == JsonValueKind.Object)
                                    {
                                        JsonElement piece;
                                        if (delta.TryGetProperty("content", out piece) && piece.ValueKind == JsonValueKind.String)
                                        {
                                            string text = piece.GetString();
                                            if (!string.IsNullOrEmpty(text))
                                            {
                                                content.Append(text);
                                                if (onDelta != null)
                                                {
                                                    onDelta(text);
                                                }
                                            }
                                        }
                                        JsonElement calls;
                                        if (delta.TryGetProperty("tool_calls", out calls) && calls.ValueKind == JsonValueKind.Array)
                                        {
                                            foreach (JsonElement call in calls.EnumerateArray())
                                            {
                                                MergeToolCall(toolCalls, call);
                                            }
                                        }
                                    }
                                    else
                                    {
                                        JsonElement message;
                                        if (choice.TryGetProperty("message", out message))
                                        {
                                            ParseMessage(message, reply, content);
                                        }
                                    }
                                }
                            }
                            catch (JsonException)
                            {
                                // 单个坏帧跳过，不要中断整个回答
                            }
                        }

                        reply.Content = content.ToString();
                        List<int> keys = new List<int>(toolCalls.Keys);
                        keys.Sort();
                        for (int i = 0; i < keys.Count; i++)
                        {
                            AiToolCall call = toolCalls[keys[i]];
                            if (!string.IsNullOrEmpty(call.Name))
                            {
                                reply.ToolCalls.Add(call);
                            }
                        }
                    }
                }
            }
            return reply;
        }

        private static void MergeToolCall(Dictionary<int, AiToolCall> accumulator, JsonElement call)
        {
            int index = 0;
            JsonElement value;
            if (call.TryGetProperty("index", out value) && value.ValueKind == JsonValueKind.Number)
            {
                index = value.GetInt32();
            }
            AiToolCall target;
            if (!accumulator.TryGetValue(index, out target))
            {
                target = new AiToolCall();
                accumulator[index] = target;
            }
            if (call.TryGetProperty("id", out value) && value.ValueKind == JsonValueKind.String)
            {
                target.Id = value.GetString();
            }
            JsonElement function;
            if (call.TryGetProperty("function", out function) && function.ValueKind == JsonValueKind.Object)
            {
                if (function.TryGetProperty("name", out value) && value.ValueKind == JsonValueKind.String)
                {
                    string name = value.GetString();
                    if (!string.IsNullOrEmpty(name))
                    {
                        target.Name = name;
                    }
                }
                if (function.TryGetProperty("arguments", out value) && value.ValueKind == JsonValueKind.String)
                {
                    string args = value.GetString();
                    if (!string.IsNullOrEmpty(args))
                    {
                        if (target.Arguments == "{}")
                        {
                            target.Arguments = string.Empty;
                        }
                        target.Arguments += args;
                    }
                }
            }
            if (string.IsNullOrEmpty(target.Arguments))
            {
                target.Arguments = "{}";
            }
        }

        private static void ParseMessage(JsonElement message, AiReply reply, StringBuilder content)
        {
            JsonElement value;
            if (message.TryGetProperty("content", out value) && value.ValueKind == JsonValueKind.String)
            {
                string text = value.GetString();
                if (!string.IsNullOrEmpty(text))
                {
                    content.Append(text);
                }
            }
            JsonElement calls;
            if (message.TryGetProperty("tool_calls", out calls) && calls.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement call in calls.EnumerateArray())
                {
                    AiToolCall toolCall = new AiToolCall();
                    if (call.TryGetProperty("id", out value) && value.ValueKind == JsonValueKind.String)
                    {
                        toolCall.Id = value.GetString();
                    }
                    JsonElement function;
                    if (call.TryGetProperty("function", out function))
                    {
                        if (function.TryGetProperty("name", out value) && value.ValueKind == JsonValueKind.String)
                        {
                            toolCall.Name = value.GetString();
                        }
                        if (function.TryGetProperty("arguments", out value) && value.ValueKind == JsonValueKind.String)
                        {
                            toolCall.Arguments = value.GetString() ?? "{}";
                        }
                    }
                    if (!string.IsNullOrEmpty(toolCall.Name))
                    {
                        reply.ToolCalls.Add(toolCall);
                    }
                }
            }
        }

        private static void ParseNonStreaming(string json, AiReply reply, StringBuilder content)
        {
            try
            {
                using (JsonDocument document = JsonDocument.Parse(json))
                {
                    JsonElement choices;
                    if (document.RootElement.TryGetProperty("choices", out choices)
                        && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
                    {
                        JsonElement message;
                        if (choices[0].TryGetProperty("message", out message))
                        {
                            ParseMessage(message, reply, content);
                        }
                    }
                    JsonElement error;
                    if (document.RootElement.TryGetProperty("error", out error))
                    {
                        reply.Error = Trim(error.ToString(), 500);
                    }
                }
            }
            catch (JsonException)
            {
                // 忽略
            }
        }

        public static string BuildRequest(AiSettings settings, IList<AiMessage> messages, bool useTools)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, WriterOptions))
                {
                    writer.WriteStartObject();
                    writer.WriteString("model", settings.Model);
                    writer.WriteBoolean("stream", true);
                    writer.WriteNumber("temperature", settings.Temperature);
                    writer.WriteStartArray("messages");
                    for (int i = 0; i < messages.Count; i++)
                    {
                        WriteMessage(writer, messages[i]);
                    }
                    writer.WriteEndArray();
                    if (useTools)
                    {
                        writer.WritePropertyName("tools");
                        writer.WriteRawValue(IdeToolRegistry.BuildToolsJson(true));
                        writer.WriteString("tool_choice", "auto");
                    }
                    writer.WriteEndObject();
                }
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private static void WriteMessage(Utf8JsonWriter writer, AiMessage message)
        {
            writer.WriteStartObject();
            writer.WriteString("role", message.Role);
            writer.WriteString("content", message.Content ?? string.Empty);
            if (!string.IsNullOrEmpty(message.ToolCallId))
            {
                writer.WriteString("tool_call_id", message.ToolCallId);
            }
            if (message.ToolCalls != null && message.ToolCalls.Count > 0)
            {
                writer.WriteStartArray("tool_calls");
                for (int i = 0; i < message.ToolCalls.Count; i++)
                {
                    AiToolCall call = message.ToolCalls[i];
                    writer.WriteStartObject();
                    writer.WriteString("id", string.IsNullOrEmpty(call.Id) ? "call_" + i : call.Id);
                    writer.WriteString("type", "function");
                    writer.WriteStartObject("function");
                    writer.WriteString("name", call.Name);
                    writer.WriteString("arguments", string.IsNullOrEmpty(call.Arguments) ? "{}" : call.Arguments);
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
        }

        private static string Trim(string text, int max)
        {
            return IdeTools.Trim(text, max);
        }
    }
}
