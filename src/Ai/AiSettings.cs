using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace FreePressIde.Ai
{
    /// <summary>
    /// AI 助手配置。默认走 OpenAI 兼容协议（OpenAI / DeepSeek / Moonshot / 本地 Ollama 都吃这一套）。
    ///
    /// 读取顺序：内置默认 → %USERPROFILE%\.freepress\ai.json（或 D:\FreePress\ai.json）→ 环境变量。
    /// 环境变量优先，方便 CI/临时切换：
    ///   FREEPRESS_AI_BASE / FREEPRESS_AI_KEY / FREEPRESS_AI_MODEL
    ///   （也认 OPENAI_BASE_URL / OPENAI_API_KEY）
    /// </summary>
    public sealed class AiSettings
    {
        public string Endpoint = "https://api.openai.com/v1";
        public string ApiKey = string.Empty;
        public string Model = "gpt-4o-mini";
        public double Temperature = 0.2;
        public bool UseTools = true;
        public string SystemPrompt =
            "你是 FreePress IDE 里的 CAD 开发助手，擅长 AutoLISP / DCL / AutoCAD .NET(C#) / FreePress 工程结构。\n" +
            "需要看代码就用 ide_read_file / ide_search；改代码前先读原文件；改完用 ide_lisp_check 检查。\n" +
            "DCL 相关问题优先用 ide_dcl_parse / ide_dcl_render 验证布局，再把结论说清楚。\n" +
            "回答用简体中文，代码块要标注语言。不要编造函数签名 —— 不确定就用 ide_lisp_docs 查。";

        public static string ConfigDirectory
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".freepress");
            }
        }

        public static string ConfigPath
        {
            get { return Path.Combine(ConfigDirectory, "ai.json"); }
        }

        public static AiSettings Load()
        {
            AiSettings settings = new AiSettings();
            try
            {
                string path = ConfigPath;
                if (!File.Exists(path) && File.Exists(@"D:\FreePress\ai.json"))
                {
                    path = @"D:\FreePress\ai.json";
                }
                if (File.Exists(path))
                {
                    using (JsonDocument document = JsonDocument.Parse(File.ReadAllText(path)))
                    {
                        JsonElement root = document.RootElement;
                        settings.Endpoint = ReadString(root, "endpoint", settings.Endpoint);
                        settings.ApiKey = ReadString(root, "apiKey", settings.ApiKey);
                        settings.Model = ReadString(root, "model", settings.Model);
                        settings.SystemPrompt = ReadString(root, "systemPrompt", settings.SystemPrompt);
                        JsonElement value;
                        if (root.TryGetProperty("temperature", out value) && value.ValueKind == JsonValueKind.Number)
                        {
                            settings.Temperature = value.GetDouble();
                        }
                        if (root.TryGetProperty("useTools", out value)
                            && (value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False))
                        {
                            settings.UseTools = value.GetBoolean();
                        }
                    }
                }
            }
            catch
            {
                // 配置文件坏了就用默认值，不要因为这个打不开聊天窗口
            }

            string env = Environment.GetEnvironmentVariable("FREEPRESS_AI_BASE");
            if (string.IsNullOrEmpty(env))
            {
                env = Environment.GetEnvironmentVariable("OPENAI_BASE_URL");
            }
            if (!string.IsNullOrEmpty(env))
            {
                settings.Endpoint = env;
            }
            env = Environment.GetEnvironmentVariable("FREEPRESS_AI_KEY");
            if (string.IsNullOrEmpty(env))
            {
                env = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
            }
            if (!string.IsNullOrEmpty(env))
            {
                settings.ApiKey = env;
            }
            env = Environment.GetEnvironmentVariable("FREEPRESS_AI_MODEL");
            if (!string.IsNullOrEmpty(env))
            {
                settings.Model = env;
            }
            return settings;
        }

        private static string ReadString(JsonElement root, string name, string fallback)
        {
            JsonElement value;
            if (root.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.String)
            {
                string text = value.GetString();
                return string.IsNullOrEmpty(text) ? fallback : text;
            }
            return fallback;
        }

        public void Save()
        {
            try
            {
                if (!Directory.Exists(ConfigDirectory))
                {
                    Directory.CreateDirectory(ConfigDirectory);
                }
                var payload = new
                {
                    endpoint = Endpoint,
                    apiKey = ApiKey,
                    model = Model,
                    temperature = Temperature,
                    useTools = UseTools,
                    systemPrompt = SystemPrompt
                };
                File.WriteAllText(ConfigPath,
                    JsonSerializer.Serialize(payload, IdeTools.JsonOut), new UTF8Encoding(false));
            }
            catch
            {
                // 保存失败不阻塞使用
            }
        }

        /// <summary>本地模型（Ollama / LM Studio / vLLM）通常不需要 key。</summary>
        public bool IsLocal
        {
            get
            {
                if (string.IsNullOrEmpty(Endpoint))
                {
                    return false;
                }
                string lower = Endpoint.ToLowerInvariant();
                return lower.Contains("localhost") || lower.Contains("127.0.0.1") || lower.Contains("0.0.0.0");
            }
        }

        public bool IsConfigured
        {
            get { return !string.IsNullOrEmpty(ApiKey) || IsLocal; }
        }

        public string ChatUrl
        {
            get
            {
                string endpoint = (Endpoint ?? string.Empty).TrimEnd('/');
                if (endpoint.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
                {
                    return endpoint;
                }
                return endpoint + "/chat/completions";
            }
        }
    }
}
