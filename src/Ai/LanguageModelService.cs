using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FreePressIde.Ai
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/contrib/chat/common/languageModels.ts
    //
    //  VS Code 的 Language Model API 是 AI 能力的核心接口层：
    //    - ILanguageModelsService：注册和管理 Language Model Provider
    //    - ILanguageModelChatProvider：扩展注册自己的模型（OpenAI/Claude/Ollama…）
    //    - ILanguageModelChatMessage / ILanguageModelChatResponse：消息与流式响应
    //    - ILanguageModelChatSelector：选择模型（vendor/id/name）
    //
    //  本实现把已有的 OpenAiClient 封装为标准的 Language Model Provider，
    //  使得 InlineChat / ChatWidget / 扩展都能用统一接口调用模型。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>消息角色。对应 VS Code 的 ChatMessageRole。</summary>
    public enum ChatMessageRole { System, User, Assistant }

    /// <summary>模型选择器。对应 VS Code 的 ILanguageModelChatSelector。</summary>
    public sealed class LanguageModelChatSelector
    {
        public string Vendor;
        public string Id;
        public string Family;
        public int? Version;
    }

    /// <summary>聊天消息。对应 VS Code 的 ILanguageModelChatMessage。</summary>
    public sealed class LanguageModelChatMessage
    {
        public ChatMessageRole Role { get; }
        public string Content { get; set; }
        public string Name { get; set; }

        public LanguageModelChatMessage(ChatMessageRole role, string content)
        {
            Role = role;
            Content = content ?? string.Empty;
        }

        public static LanguageModelChatMessage System(string text) => new LanguageModelChatMessage(ChatMessageRole.System, text);
        public static LanguageModelChatMessage User(string text) => new LanguageModelChatMessage(ChatMessageRole.User, text);
        public static LanguageModelChatMessage Assistant(string text) => new LanguageModelChatMessage(ChatMessageRole.Assistant, text);
    }

    /// <summary>流式响应片段。</summary>
    public sealed class LanguageModelChatResponseDelta
    {
        public string Text { get; set; }
    }

    /// <summary>模型元数据。对应 VS Code 的 ILanguageModelChatMetadata。</summary>
    public sealed class LanguageModelChatMetadata
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Vendor { get; set; }
        public string Family { get; set; }
        public string Version { get; set; }
        public int MaxInputTokens { get; set; } = 128000;
        public string Tooltip { get; set; }
        public string Description { get; set; }
    }

    /// <summary>
    /// Language Model Chat Provider 接口。
    /// 对应 VS Code 的 ILanguageModelChatProvider。
    /// 扩展实现此接口来注册自己的模型。
    /// </summary>
    public interface ILanguageModelChatProvider
    {
        /// <summary>Provider 标识。</summary>
        string Id { get; }

        /// <summary>提供模型列表。</summary>
        Task<List<LanguageModelChatMetadata>> ProvideModelsAsync(CancellationToken token);

        /// <summary>发送聊天请求（流式）。</summary>
        Task<LanguageModelChatResponse> SendRequestAsync(
            List<LanguageModelChatMessage> messages,
            Dictionary<string, object> options,
            Action<LanguageModelChatResponseDelta> onDelta,
            CancellationToken token);
    }

    /// <summary>聊天响应。对应 VS Code 的 ILanguageModelChatResponse。</summary>
    public sealed class LanguageModelChatResponse
    {
        public string Content { get; set; } = string.Empty;
        public string Error { get; set; }
        public string FinishReason { get; set; }
        public List<AiToolCall> ToolCalls { get; set; } = new List<AiToolCall>();

        public bool Ok => string.IsNullOrEmpty(Error);
    }

    /// <summary>
    /// Language Model 服务。对应 VS Code 的 ILanguageModelsService。
    /// 统一管理所有注册的模型 Provider，提供模型发现和请求分发。
    /// </summary>
    public sealed class LanguageModelService
    {
        private static readonly LanguageModelService _instance = new LanguageModelService();
        public static LanguageModelService Instance => _instance;

        private readonly List<ILanguageModelChatProvider> _providers = new List<ILanguageModelChatProvider>();
        private readonly Dictionary<string, LanguageModelChatMetadata> _modelCache =
            new Dictionary<string, LanguageModelChatMetadata>(StringComparer.OrdinalIgnoreCase);

        /// <summary>模型列表变化事件。</summary>
        public event Action OnDidChangeModels;

        /// <summary>注册 Provider。</summary>
        public void RegisterProvider(ILanguageModelChatProvider provider)
        {
            if (provider == null) return;
            _providers.Add(provider);
            OnDidChangeModels?.Invoke();
        }

        /// <summary>注销 Provider。</summary>
        public void UnregisterProvider(string providerId)
        {
            _providers.RemoveAll(p => string.Equals(p.Id, providerId, StringComparison.OrdinalIgnoreCase));
            OnDidChangeModels?.Invoke();
        }

        /// <summary>获取所有可用模型。</summary>
        public async Task<List<LanguageModelChatMetadata>> GetModelsAsync(CancellationToken token = default)
        {
            var result = new List<LanguageModelChatMetadata>();
            foreach (var provider in _providers.ToList())
            {
                try
                {
                    var models = await provider.ProvideModelsAsync(token).ConfigureAwait(false);
                    if (models != null)
                    {
                        foreach (var m in models)
                        {
                            _modelCache[m.Id] = m;
                            result.Add(m);
                        }
                    }
                }
                catch { /* 某个 Provider 挂了不影响其他 */ }
            }

            // 如果没有 Provider 注册，返回内置默认模型
            if (result.Count == 0)
            {
                var settings = AiSettings.Load();
                if (!string.IsNullOrEmpty(settings?.Model))
                {
                    result.Add(new LanguageModelChatMetadata
                    {
                        Id = settings.Model,
                        Name = settings.Model,
                        Vendor = "openai-compatible",
                        Family = "default",
                        Version = "1"
                    });
                }
            }

            return result;
        }

        /// <summary>根据选择器查找模型。</summary>
        public LanguageModelChatMetadata FindModel(LanguageModelChatSelector selector)
        {
            if (selector == null)
            {
                // 返回第一个可用模型
                return _modelCache.Values.FirstOrDefault();
            }

            foreach (var model in _modelCache.Values)
            {
                if (!string.IsNullOrEmpty(selector.Id) &&
                    !string.Equals(model.Id, selector.Id, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.IsNullOrEmpty(selector.Vendor) &&
                    !string.Equals(model.Vendor, selector.Vendor, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.IsNullOrEmpty(selector.Family) &&
                    !string.Equals(model.Family, selector.Family, StringComparison.OrdinalIgnoreCase))
                    continue;
                return model;
            }
            return null;
        }

        /// <summary>发送聊天请求。</summary>
        public async Task<LanguageModelChatResponse> SendRequestAsync(
            List<LanguageModelChatMessage> messages,
            LanguageModelChatSelector selector,
            Dictionary<string, object> options,
            Action<LanguageModelChatResponseDelta> onDelta,
            CancellationToken token)
        {
            // 转换为 AiMessage
            var aiMessages = new List<AiMessage>();
            foreach (var msg in messages)
            {
                AiMessage ai = msg.Role == ChatMessageRole.System
                    ? AiMessage.System(msg.Content)
                    : msg.Role == ChatMessageRole.User
                        ? AiMessage.User(msg.Content)
                        : AiMessage.Assistant(msg.Content, null);
                aiMessages.Add(ai);
            }

            var settings = AiSettings.Load();
            bool useTools = options != null && options.TryGetValue("useTools", out var ut) && ut is bool b && b;
            string systemPrompt = string.Empty;
            if (options != null && options.TryGetValue("systemPrompt", out var sp) && sp is string s)
                systemPrompt = s;

            Action<string> deltaCallback = onDelta != null
                ? s => onDelta(new LanguageModelChatResponseDelta { Text = s })
                : null;
            var reply = await OpenAiClient.CompleteAsync(settings, aiMessages, useTools, deltaCallback, token).ConfigureAwait(false);
            return new LanguageModelChatResponse
            {
                Content = reply.Content,
                Error = reply.Error,
                FinishReason = reply.FinishReason,
                ToolCalls = reply.ToolCalls
            };
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/contrib/chat/common/chatService/chatService.ts
    //  ChatService：管理聊天会话的创建、发送、历史。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>聊天请求。对应 VS Code 的 IChatRequestModel。</summary>
    public sealed class ChatRequest
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public string Prompt { get; set; }
        public List<string> Attachments { get; set; } = new List<string>();
        public DateTime Timestamp { get; } = DateTime.Now;
    }

    /// <summary>聊天响应。对应 VS Code 的 IChatResponseModel。</summary>
    public sealed class ChatResponse
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public string Content { get; set; } = string.Empty;
        public List<AiToolTrace> ToolTraces { get; set; } = new List<AiToolTrace>();
        public string Error { get; set; }
        public DateTime Timestamp { get; } = DateTime.Now;
        public bool IsComplete { get; set; }
    }

    /// <summary>聊天会话。对应 VS Code 的 IChatModel。</summary>
    public sealed class ChatSession
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public string Title { get; set; } = "新对话";
        public List<ChatRequest> Requests { get; } = new List<ChatRequest>();
        public List<ChatResponse> Responses { get; } = new List<ChatResponse>();
        public List<LanguageModelChatMessage> History { get; } = new List<LanguageModelChatMessage>();
        public DateTime CreatedAt { get; } = DateTime.Now;

        public event Action<ChatRequest, ChatResponse> OnTurnComplete;
        public event Action<string> OnDelta;

        /// <summary>发送一条消息并获取 AI 回复。</summary>
        public async Task<ChatResponse> SendAsync(string prompt, bool useTools, string systemPrompt, CancellationToken token)
        {
            var request = new ChatRequest { Prompt = prompt };
            Requests.Add(request);

            // 添加到历史
            History.Add(LanguageModelChatMessage.User(prompt));

            var response = new ChatResponse();

            try
            {
                var reply = await LanguageModelService.Instance.SendRequestAsync(
                    History,
                    null,
                    new Dictionary<string, object>
                    {
                        ["useTools"] = useTools,
                        ["systemPrompt"] = systemPrompt ?? string.Empty
                    },
                    delta =>
                    {
                        response.Content += delta.Text;
                        OnDelta?.Invoke(delta.Text);
                    },
                    token).ConfigureAwait(false);

                if (!reply.Ok)
                {
                    response.Error = reply.Error;
                }
                else
                {
                    // 将 AI 回复添加到历史
                    History.Add(LanguageModelChatMessage.Assistant(reply.Content));
                }

                response.IsComplete = true;
            }
            catch (OperationCanceledException)
            {
                response.Error = "已取消";
                response.IsComplete = true;
            }
            catch (Exception ex)
            {
                response.Error = ex.Message;
                response.IsComplete = true;
            }

            Responses.Add(response);
            OnTurnComplete?.Invoke(request, response);
            return response;
        }
    }

    /// <summary>
    /// Chat 服务。对应 VS Code 的 IChatService。
    /// 管理所有活跃的聊天会话。
    /// </summary>
    public sealed class ChatService
    {
        private static readonly ChatService _instance = new ChatService();
        public static ChatService Instance => _instance;

        private readonly List<ChatSession> _sessions = new List<ChatSession>();
        private ChatSession _activeSession;

        /// <summary>会话列表变化事件。</summary>
        public event Action OnDidChangeSessions;

        /// <summary>当前活跃会话。</summary>
        public ChatSession ActiveSession
        {
            get => _activeSession;
            set
            {
                _activeSession = value;
                OnDidChangeSessions?.Invoke();
            }
        }

        /// <summary>所有会话。</summary>
        public IReadOnlyList<ChatSession> Sessions => _sessions;

        /// <summary>创建新会话。</summary>
        public ChatSession CreateSession(string title = null)
        {
            var session = new ChatSession { Title = title ?? "新对话" };
            _sessions.Add(session);
            _activeSession = session;
            OnDidChangeSessions?.Invoke();
            return session;
        }

        /// <summary>删除会话。</summary>
        public void DeleteSession(string sessionId)
        {
            _sessions.RemoveAll(s => s.Id == sessionId);
            if (_activeSession?.Id == sessionId)
                _activeSession = _sessions.FirstOrDefault();
            OnDidChangeSessions?.Invoke();
        }
    }
}
