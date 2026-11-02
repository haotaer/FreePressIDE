using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FreePressIde.Ai
{
    /// <summary>一次工具调用的痕迹，返回给调用方看"AI 到底动了什么"。</summary>
    public sealed class AiToolTrace
    {
        public string Name = string.Empty;
        public string Arguments = string.Empty;
        public string Result = string.Empty;
        public bool IsError;
    }

    public sealed class AiTurnResult
    {
        public string Content = string.Empty;
        public string Error;
        public string FinishReason = string.Empty;
        public List<AiToolTrace> Tools = new List<AiToolTrace>();

        public bool Ok
        {
            get { return string.IsNullOrEmpty(Error); }
        }
    }

    /// <summary>
    /// 无界面的"模型 + 工具"跑一轮的封装。
    ///
    /// 存在的理由：AI 面板、HTTP API 必须做到**同样的提问得到同样的动作**。
    /// 只要两边都走这里，就不会出现"面板里会让 AI 改文件、API 里只回一段文字"这种偏差。
    /// 工具本身仍然全部落在 IdeToolRegistry 上，所以 MCP / CLI 调到的也是同一批实现。
    /// </summary>
    public static class AiAgent
    {
        public const int DefaultMaxRounds = 6;

        /// <summary>
        /// 跑一轮对话（含工具调用回环）。history 会被原地追加 assistant/tool 消息，
        /// 调用方可以继续用它做多轮。
        /// </summary>
        public static async Task<AiTurnResult> RunAsync(
            AiSettings settings,
            IList<AiMessage> history,
            bool useTools,
            string systemPrompt,
            Action<string> onDelta,
            CancellationToken cancellation)
        {
            AiTurnResult turn = new AiTurnResult();
            if (settings == null)
            {
                turn.Error = "没有配置 AI 服务（endpoint / model）。可用 ide_settings 或 ~/.freepress/ai.json 配置。";
                return turn;
            }
            if (history == null)
            {
                history = new List<AiMessage>();
            }

            for (int round = 0; round < DefaultMaxRounds; round++)
            {
                List<AiMessage> messages = new List<AiMessage>();
                messages.Add(AiMessage.System(systemPrompt ?? string.Empty));
                messages.AddRange(history);

                AiReply reply = await OpenAiClient.CompleteAsync(settings, messages, useTools, onDelta, cancellation)
                    .ConfigureAwait(false);
                if (!reply.Ok)
                {
                    turn.Error = reply.Error;
                    return turn;
                }
                if (!string.IsNullOrEmpty(reply.Content))
                {
                    turn.Content += reply.Content;
                }
                turn.FinishReason = reply.FinishReason ?? string.Empty;
                history.Add(AiMessage.Assistant(reply.Content, reply.ToolCalls));

                if (reply.ToolCalls == null || reply.ToolCalls.Count == 0)
                {
                    return turn;
                }

                for (int i = 0; i < reply.ToolCalls.Count; i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    AiToolCall call = reply.ToolCalls[i];
                    string result;
                    bool isError;
                    try
                    {
                        using (JsonDocument document = ParseArguments(call.Arguments))
                        {
                            IdeToolResult toolResult = IdeToolRegistry.Invoke(call.Name, document.RootElement);
                            isError = toolResult.IsError;
                            result = (isError ? "[工具报错] " : string.Empty) + toolResult.Text;
                        }
                    }
                    catch (Exception ex)
                    {
                        isError = true;
                        result = "[工具参数解析失败] " + ex.Message;
                    }
                    turn.Tools.Add(new AiToolTrace
                    {
                        Name = call.Name,
                        Arguments = call.Arguments,
                        Result = result,
                        IsError = isError
                    });
                    history.Add(AiMessage.Tool(string.IsNullOrEmpty(call.Id) ? "call_" + i : call.Id, call.Name, result));
                }
            }
            // 跑满轮次还没收敛：不算错，但要让调用方知道可能没做完
            if (string.IsNullOrEmpty(turn.FinishReason))
            {
                turn.FinishReason = "max_rounds";
            }
            return turn;
        }

        public static JsonDocument ParseArguments(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return JsonDocument.Parse("{}");
            }
            try
            {
                return JsonDocument.Parse(json);
            }
            catch
            {
                return JsonDocument.Parse("{}");
            }
        }

        /// <summary>把历史消息序列化成 JSON（API 返回 tool 痕迹时用）。</summary>
        public static string TracesJson(IList<AiToolTrace> traces)
        {
            if (traces == null || traces.Count == 0)
            {
                return "[]";
            }
            List<object> list = new List<object>();
            foreach (AiToolTrace trace in traces)
            {
                list.Add(new
                {
                    name = trace.Name,
                    arguments = trace.Arguments,
                    isError = trace.IsError,
                    result = trace.Result != null && trace.Result.Length > 4000
                        ? trace.Result.Substring(0, 4000) + "…"
                        : trace.Result
                });
            }
            return JsonSerializer.Serialize(list, IdeTools.JsonOut);
        }
    }
}
