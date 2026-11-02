using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace FreePressIde.Ai
{
    /// <summary>一个被探测到的 AI 软件。</summary>
    public sealed class AiAppInfo
    {
        public string Name;
        public string Vendor;
        /// <summary>"本地模型服务" / "MCP 客户端" / "聊天客户端" / "编程助手"</summary>
        public string Category;
        public string ExePath;
        public string InstallDir;

        /// <summary>可写入的 MCP 配置文件（null 表示这个软件不支持自动写配置）。</summary>
        public string ConfigPath;

        /// <summary>配置文件里 mcpServers 字段叫什么：mcpServers / servers / mcp.servers。</summary>
        public string ConfigKey = "mcpServers";

        /// <summary>本地 OpenAI 兼容端点（如 http://127.0.0.1:11434/v1），null 表示不是本地服务。</summary>
        public string Endpoint;

        /// <summary>说明/需要人工处理的地方。</summary>
        public string Note = string.Empty;

        public bool Detected
        {
            get { return !string.IsNullOrEmpty(ExePath) || !string.IsNullOrEmpty(InstallDir); }
        }

        public bool AlreadyConfigured
        {
            get
            {
                try
                {
                    if (string.IsNullOrEmpty(ConfigPath) || !File.Exists(ConfigPath))
                    {
                        return false;
                    }
                    string text = File.ReadAllText(ConfigPath);
                    return text.IndexOf("FreePress", StringComparison.OrdinalIgnoreCase) >= 0;
                }
                catch
                {
                    return false;
                }
            }
        }
    }

    /// <summary>
    /// 扫描本机装了哪些 AI 软件，并把 FreePress 的 MCP 服务器写进它们各自的配置文件。
    ///
    /// 两类目标，处理方式不同：
    ///   1) **MCP 客户端**（Claude Desktop / Cursor / Windsurf / VS Code / CodeBuddy /
    ///      Cline / Continue…）：往它的 mcp.json 里合并一条 "FreePress IDE" 服务，
    ///      之后在那些软件里就能直接调 IDE 的 37 个工具。
    ///   2) **本地模型服务**（Ollama / LM Studio / Jan / LocalAI…）：探测 OpenAI 兼容端口，
    ///      探通了就把 endpoint + 模型名写进 IDE 自己的 ai.json，AI 助手立刻可用，
    ///      不需要联网也不需要 API Key。
    ///
    /// 只做"探测 + 写配置"，不启动、不修改别人的程序。
    /// </summary>
    public static class AiToolDiscovery
    {
        /// <summary>已知软件清单：探测路径 + 配置位置。</summary>
        private static List<AiAppInfo> BuildCatalog()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            var list = new List<AiAppInfo>();

            // ---------------- MCP 客户端 ----------------
            list.Add(new AiAppInfo
            {
                Name = "Claude Desktop",
                Vendor = "Anthropic",
                Category = "MCP 客户端",
                InstallDir = Path.Combine(localAppData, "AnthropicClaude"),
                ExePath = FirstExisting(
                    Path.Combine(localAppData, "AnthropicClaude", "claude.exe"),
                    Path.Combine(programFiles, "Claude", "Claude.exe")),
                ConfigPath = Path.Combine(appData, "Claude", "claude_desktop_config.json"),
                ConfigKey = "mcpServers"
            });

            list.Add(new AiAppInfo
            {
                Name = "Cursor",
                Vendor = "Anysphere",
                Category = "MCP 客户端",
                InstallDir = Path.Combine(localAppData, "Programs", "cursor"),
                ExePath = FirstExisting(Path.Combine(localAppData, "Programs", "cursor", "Cursor.exe")),
                ConfigPath = Path.Combine(userProfile, ".cursor", "mcp.json"),
                ConfigKey = "mcpServers"
            });

            list.Add(new AiAppInfo
            {
                Name = "Windsurf",
                Vendor = "Codeium",
                Category = "MCP 客户端",
                InstallDir = Path.Combine(localAppData, "Programs", "Windsurf"),
                ExePath = FirstExisting(Path.Combine(localAppData, "Programs", "Windsurf", "Windsurf.exe")),
                ConfigPath = Path.Combine(userProfile, ".codeium", "windsurf", "mcp_config.json"),
                ConfigKey = "mcpServers"
            });

            list.Add(new AiAppInfo
            {
                Name = "VS Code（GitHub Copilot）",
                Vendor = "Microsoft",
                Category = "MCP 客户端",
                InstallDir = Path.Combine(localAppData, "Programs", "Microsoft VS Code"),
                ExePath = FirstExisting(Path.Combine(localAppData, "Programs", "Microsoft VS Code", "Code.exe")),
                // VS Code 用工作区级 .vscode/mcp.json，字段是 servers
                ConfigPath = Path.Combine(userProfile, ".vscode", "mcp.json"),
                ConfigKey = "servers",
                Note = "VS Code 的 MCP 一般放工作区 .vscode/mcp.json；这里写到用户级，也可手动复制该片段。"
            });

            list.Add(new AiAppInfo
            {
                Name = "CodeBuddy",
                Vendor = "腾讯",
                Category = "MCP 客户端",
                InstallDir = Path.Combine(localAppData, "Programs", "CodeBuddy"),
                ExePath = FirstExisting(Path.Combine(localAppData, "Programs", "CodeBuddy", "CodeBuddy.exe")),
                ConfigPath = Path.Combine(userProfile, ".codebuddy", "mcp.json"),
                ConfigKey = "mcpServers"
            });

            list.Add(new AiAppInfo
            {
                Name = "Trae",
                Vendor = "字节跳动",
                Category = "MCP 客户端",
                InstallDir = Path.Combine(localAppData, "Programs", "Trae"),
                ExePath = FirstExisting(
                    Path.Combine(localAppData, "Programs", "Trae", "Trae.exe"),
                    Path.Combine(localAppData, "Programs", "Trae CN", "Trae CN.exe")),
                ConfigPath = Path.Combine(userProfile, ".trae", "mcp.json"),
                ConfigKey = "mcpServers"
            });

            list.Add(new AiAppInfo
            {
                Name = "Cline",
                Vendor = "Cline",
                Category = "MCP 客户端",
                ConfigPath = Path.Combine(appData, "Code", "User", "globalStorage",
                    "saoudrizwan.claude-dev", "settings", "cline_mcp_settings.json"),
                ConfigKey = "mcpServers",
                Note = "作为 VS Code 扩展存在，先装 VS Code 并安装 Cline。"
            });

            list.Add(new AiAppInfo
            {
                Name = "Continue",
                Vendor = "Continue",
                Category = "MCP 客户端",
                ConfigPath = Path.Combine(userProfile, ".continue", "config.json"),
                ConfigKey = "mcpServers",
                Note = "写进 continue 的 config.json；新版也可用 ~/.continue/mcpServers/*.yaml。"
            });

            // ---------------- 本地模型服务 ----------------
            list.Add(new AiAppInfo
            {
                Name = "Ollama",
                Vendor = "Ollama",
                Category = "本地模型服务",
                ExePath = FirstExisting(
                    Path.Combine(localAppData, "Programs", "Ollama", "ollama.exe"),
                    Path.Combine(programFiles, "Ollama", "ollama.exe")),
                InstallDir = Path.Combine(localAppData, "Programs", "Ollama"),
                Endpoint = "http://127.0.0.1:11434/v1",
                Note = "写进 IDE 的 AI 设置后可直接用本地模型，无需 Key。"
            });

            list.Add(new AiAppInfo
            {
                Name = "LM Studio",
                Vendor = "LM Studio",
                Category = "本地模型服务",
                ExePath = FirstExisting(
                    Path.Combine(localAppData, "Programs", "LM Studio", "LM Studio.exe"),
                    Path.Combine(userProfile, ".lmstudio", "bin", "lms.exe")),
                InstallDir = Path.Combine(localAppData, "Programs", "LM Studio"),
                Endpoint = "http://127.0.0.1:1234/v1",
                Note = "需在 LM Studio 里启动 Local Server（端口 1234）。"
            });

            list.Add(new AiAppInfo
            {
                Name = "Jan",
                Vendor = "Jan",
                Category = "本地模型服务",
                ExePath = FirstExisting(Path.Combine(localAppData, "Programs", "Jan", "Jan.exe")),
                InstallDir = Path.Combine(localAppData, "Programs", "Jan"),
                Endpoint = "http://127.0.0.1:1337/v1"
            });

            list.Add(new AiAppInfo
            {
                Name = "LocalAI",
                Vendor = "LocalAI",
                Category = "本地模型服务",
                Endpoint = "http://127.0.0.1:8080/v1"
            });

            list.Add(new AiAppInfo
            {
                Name = "GPT4All",
                Vendor = "Nomic",
                Category = "本地模型服务",
                ExePath = FirstExisting(Path.Combine(localAppData, "Programs", "gpt4all", "GPT4All.exe")),
                InstallDir = Path.Combine(localAppData, "Programs", "gpt4all"),
                Endpoint = "http://127.0.0.1:4891/v1"
            });

            // ---------------- 聊天 / 编程助手（仅探测） ----------------
            AddDetectOnly(list, "ChatGPT", "OpenAI", "聊天客户端",
                Path.Combine(localAppData, "Programs", "ChatGPT", "ChatGPT.exe"));
            AddDetectOnly(list, "Cherry Studio", "Cherry", "聊天客户端",
                Path.Combine(localAppData, "Programs", "Cherry Studio", "Cherry Studio.exe"));
            AddDetectOnly(list, "Chatbox", "Chatbox", "聊天客户端",
                Path.Combine(localAppData, "Programs", "Chatbox", "Chatbox.exe"));
            AddDetectOnly(list, "AnythingLLM", "Mintplex", "聊天客户端",
                Path.Combine(localAppData, "Programs", "AnythingLLM", "AnythingLLM.exe"));
            AddDetectOnly(list, "通义灵码", "阿里云", "编程助手",
                Path.Combine(userProfile, ".lingma"));
            AddDetectOnly(list, "文心快码 Baidu Comate", "百度", "编程助手",
                Path.Combine(userProfile, ".comate"));
            AddDetectOnly(list, "CodeGeeX", "智谱", "编程助手",
                Path.Combine(userProfile, ".codegeex"));
            AddDetectOnly(list, "讯飞星火", "科大讯飞", "编程助手",
                Path.Combine(userProfile, ".spark"));
            AddDetectOnly(list, "豆包", "字节跳动", "聊天客户端",
                Path.Combine(userProfile, "AppData", "Local", "Doubao", "Doubao.exe"));
            AddDetectOnly(list, "Kimi", "月之暗面", "聊天客户端",
                Path.Combine(userProfile, ".kimi"));
            AddDetectOnly(list, "DeepSeek 助手", "深度求索", "聊天客户端",
                Path.Combine(userProfile, ".deepseek"));

            return list;
        }

        private static void AddDetectOnly(List<AiAppInfo> list, string name, string vendor, string category, string path)
        {
            var info = new AiAppInfo
            {
                Name = name,
                Vendor = vendor,
                Category = category,
                Note = "只做探测：这个软件没有公开的本地 MCP 配置写入位置。"
            };
            if (Directory.Exists(path))
            {
                info.InstallDir = path;
            }
            else if (File.Exists(path))
            {
                info.ExePath = path;
            }
            list.Add(info);
        }

        private static string FirstExisting(params string[] paths)
        {
            foreach (string path in paths)
            {
                try
                {
                    if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    {
                        return path;
                    }
                }
                catch
                {
                }
            }
            return null;
        }

        /// <summary>扫描一遍本机（纯文件系统探测，注册表/进程都不动，毫秒级）。</summary>
        public static List<AiAppInfo> Detect()
        {
            List<AiAppInfo> all = BuildCatalog();
            var result = new List<AiAppInfo>();
            foreach (AiAppInfo app in all)
            {
                if (app.Detected || (app.ConfigPath != null && File.Exists(app.ConfigPath)))
                {
                    result.Add(app);
                }
            }
            return result;
        }

        /// <summary>探测本地 OpenAI 兼容服务是否在跑，并取第一个可用模型名。</summary>
        public static bool ProbeOpenAiEndpoint(string baseUrl, out string model, out string error)
        {
            model = null;
            error = null;
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                error = "空端点";
                return false;
            }
            try
            {
                string url = baseUrl.TrimEnd('/') + "/models";
                using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) })
                {
                    HttpResponseMessage response = client.GetAsync(url).GetAwaiter().GetResult();
                    if (!response.IsSuccessStatusCode)
                    {
                        error = "HTTP " + (int)response.StatusCode;
                        return false;
                    }
                    string json = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    using (JsonDocument document = JsonDocument.Parse(json))
                    {
                        JsonElement root = document.RootElement;
                        JsonElement data;
                        if (root.TryGetProperty("data", out data) && data.ValueKind == JsonValueKind.Array)
                        {
                            foreach (JsonElement item in data.EnumerateArray())
                            {
                                JsonElement id;
                                if (item.TryGetProperty("id", out id) && id.ValueKind == JsonValueKind.String)
                                {
                                    model = id.GetString();
                                    break;
                                }
                            }
                        }
                        else if (root.TryGetProperty("models", out data) && data.ValueKind == JsonValueKind.Array)
                        {
                            foreach (JsonElement item in data.EnumerateArray())
                            {
                                JsonElement name;
                                if (item.TryGetProperty("name", out name) && name.ValueKind == JsonValueKind.String)
                                {
                                    model = name.GetString();
                                    break;
                                }
                            }
                        }
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name;
                return false;
            }
        }

        /// <summary>生成要写进各家 MCP 配置的服务器条目（value 侧）。</summary>
        public static JsonObject BuildServerEntry()
        {
            string exe = Process.GetCurrentProcess().MainModule != null
                ? Process.GetCurrentProcess().MainModule.FileName
                : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.exe");
            var entry = new JsonObject
            {
                ["command"] = exe,
                ["args"] = new JsonArray("--mcp"),
                ["env"] = new JsonObject { ["FREEPRESS_WORKSPACE"] = "D:\\FreePress" }
            };
            return entry;
        }

        public const string ServerName = "freepress-ide";

        /// <summary>
        /// 把 MCP 服务器合并进目标配置文件。
        /// 已存在同名条目会覆盖；文件里其它内容一律保留（不动别人的配置）。
        /// </summary>
        public static bool WriteMcpConfig(AiAppInfo app, out string message)
        {
            message = null;
            if (app == null || string.IsNullOrEmpty(app.ConfigPath))
            {
                message = "这个软件没有可写入的配置位置。";
                return false;
            }
            try
            {
                string dir = Path.GetDirectoryName(app.ConfigPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                JsonObject root;
                if (File.Exists(app.ConfigPath))
                {
                    string text = File.ReadAllText(app.ConfigPath);
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        root = new JsonObject();
                    }
                    else
                    {
                        JsonNode node = JsonNode.Parse(text, null,
                            new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                        root = node as JsonObject;
                        if (root == null)
                        {
                            message = "配置文件顶层不是对象，未修改：" + app.ConfigPath;
                            return false;
                        }
                    }
                    // 备份一次，改坏了能回滚
                    File.Copy(app.ConfigPath, app.ConfigPath + ".bak", true);
                }
                else
                {
                    root = new JsonObject();
                }

                string key = string.IsNullOrEmpty(app.ConfigKey) ? "mcpServers" : app.ConfigKey;
                JsonObject servers;
                if (root[key] is JsonObject existing)
                {
                    servers = existing;
                }
                else
                {
                    servers = new JsonObject();
                    root[key] = servers;
                }
                servers[ServerName] = BuildServerEntry();

                string output = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(app.ConfigPath, output, new UTF8Encoding(false));
                message = "已写入 " + app.ConfigPath;
                return true;
            }
            catch (Exception ex)
            {
                message = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        /// <summary>把本地模型服务写进 IDE 的 AI 设置（endpoint / 模型 / 占位 Key）。</summary>
        public static bool ApplyAsIdeEndpoint(AiAppInfo app, string model, out string message)
        {
            message = null;
            if (app == null || string.IsNullOrEmpty(app.Endpoint))
            {
                message = "这个条目不是本地模型服务。";
                return false;
            }
            try
            {
                AiSettings settings = AiSettings.Load();
                settings.Endpoint = app.Endpoint;
                if (!string.IsNullOrEmpty(model))
                {
                    settings.Model = model;
                }
                if (string.IsNullOrEmpty(settings.ApiKey))
                {
                    // 本地服务不校验 Key，但 OpenAI 客户端库要求非空
                    settings.ApiKey = "local";
                }
                settings.Save();
                message = "已写入 AI 设置：" + app.Endpoint + " / " + (model ?? settings.Model);
                return true;
            }
            catch (Exception ex)
            {
                message = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }
    }
}
