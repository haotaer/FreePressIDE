using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  191. LSP Client 语言服务器协议客户端 — 参考: vscode-languageclient
    //  VS Code: Language Server Protocol client implementation.
    // ════════════════════════════════════════════════════════════════

    public sealed class LSPMessage
    {
        public string Method { get; set; }
        public object Params { get; set; }
        public object Result { get; set; }
        public object Error { get; set; }
        public int? Id { get; set; }
    }

    /// <summary>
    /// LSP 客户端。对应 VS Code 的 LanguageClient。
    /// 通过 stdio 与语言服务器通信。
    /// </summary>
    public sealed class LSPClient : IDisposable
    {
        private Process _serverProcess;
        private bool _disposed;
        private int _requestId = 0;
        private readonly Dictionary<int, TaskCompletionSource<object>> _pending = new Dictionary<int, TaskCompletionSource<object>>();
        public bool IsRunning => _serverProcess != null && !_serverProcess.HasExited;
        public Action<LSPMessage> OnNotification { get; set; }
        public Action<LSPMessage> OnResponse { get; set; }
        public string ServerCommand { get; set; }

        public LSPClient(string serverCommand) { ServerCommand = serverCommand ?? ""; }

        public void Start(string workspaceRoot = null)
        {
            if (IsRunning || string.IsNullOrEmpty(ServerCommand)) return;
            try
            {
                var parts = ServerCommand.Split(new[] { ' ' }, 2);
                var psi = new ProcessStartInfo { FileName = parts[0], RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                if (parts.Length > 1) psi.Arguments = parts[1];
                if (workspaceRoot != null) psi.WorkingDirectory = workspaceRoot;
                _serverProcess = Process.Start(psi);
                Task.Run(ReadLoop);
                // 发送 initialize 请求
                SendRequest("initialize", new { processId = Process.GetCurrentProcess().Id, rootUri = workspaceRoot, capabilities = new { } });
                NotificationService.Instance.Info("LSP 服务器已启动: " + ServerCommand);
            }
            catch (Exception ex) { NotificationService.Instance.Info("LSP 启动失败: " + ex.Message); }
        }

        public Task<object> SendRequest(string method, object parameters)
        {
            int id = ++_requestId;
            var tcs = new TaskCompletionSource<object>();
            _pending[id] = tcs;
            var msg = new { jsonrpc = "2.0", id, method, @params = parameters };
            SendMessage(msg);
            return tcs.Task;
        }

        public void SendNotification(string method, object parameters)
        {
            var msg = new { jsonrpc = "2.0", method, @params = parameters };
            SendMessage(msg);
        }

        private void SendMessage(object message)
        {
            if (_serverProcess?.HasExited != false) return;
            try
            {
                var json = System.Text.Json.JsonSerializer.Serialize(message);
                var content = Encoding.UTF8.GetBytes(json);
                var header = "Content-Length: " + content.Length + "\r\n\r\n";
                _serverProcess.StandardInput.BaseStream.Write(Encoding.UTF8.GetBytes(header), 0, header.Length);
                _serverProcess.StandardInput.BaseStream.Write(content, 0, content.Length);
                _serverProcess.StandardInput.BaseStream.Flush();
            }
            catch { }
        }

        private async Task ReadLoop()
        {
            var stream = _serverProcess?.StandardOutput.BaseStream;
            if (stream == null) return;
            while (!_disposed && _serverProcess != null && !_serverProcess.HasExited)
            {
                try
                {
                    // 读取 header
                    var headerBytes = new byte[1];
                    var headerSb = new StringBuilder();
                    while (true)
                    {
                        int b = stream.ReadByte();
                        if (b == -1) return;
                        headerSb.Append((char)b);
                        if (headerSb.ToString().EndsWith("\r\n\r\n")) break;
                    }
                    var header = headerSb.ToString();
                    int contentLength = 0;
                    foreach (var line in header.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries))
                        if (line.StartsWith("Content-Length:")) contentLength = int.Parse(line.Substring(15).Trim());
                    if (contentLength <= 0) continue;
                    // 读取 body
                    var bodyBytes = new byte[contentLength];
                    int read = 0;
                    while (read < contentLength) { int n = stream.Read(bodyBytes, read, contentLength - read); if (n == 0) return; read += n; }
                    var json = Encoding.UTF8.GetString(bodyBytes);
                    var msg = System.Text.Json.JsonSerializer.Deserialize<JsonElement>(json);
                    ProcessMessage(msg);
                }
                catch { return; }
            }
        }

        private void ProcessMessage(System.Text.Json.JsonElement msg)
        {
            if (msg.TryGetProperty("id", out var idEl) && msg.TryGetProperty("result", out var resultEl))
            {
                int id = idEl.GetInt32();
                if (_pending.TryGetValue(id, out var tcs)) { _pending.Remove(id); tcs.SetResult(resultEl); }
                OnResponse?.Invoke(new LSPMessage { Id = id, Result = resultEl });
            }
            else if (msg.TryGetProperty("method", out var methodEl))
            {
                string method = methodEl.GetString();
                var paramsEl = msg.TryGetProperty("params", out var p) ? p : default;
                OnNotification?.Invoke(new LSPMessage { Method = method, Params = paramsEl });
            }
        }

        public void Stop()
        {
            try { if (_serverProcess != null && !_serverProcess.HasExited) { SendNotification("shutdown", null); _serverProcess.Kill(); } } catch { }
            _serverProcess = null;
        }

        public void Dispose() { _disposed = true; Stop(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  192. MCP Client Model Context Protocol 客户端 — 参考: workbench/contrib/mcp/
    //  VS Code: Model Context Protocol for AI agent tool integration.
    // ════════════════════════════════════════════════════════════════

    public sealed class McpTool
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string InputSchema { get; set; }
    }

    public sealed class McpServerHost
    {
        public string Name { get; set; }
        public string Command { get; set; }
        public bool IsRunning { get; set; }
        public List<McpTool> Tools { get; set; } = new List<McpTool>();
    }

    /// <summary>
    /// MCP 客户端。对应 VS Code 的 McpService。
    /// 管理多个 MCP 服务器及其工具。
    /// </summary>
    public sealed class McpClient
    {
        private static readonly Lazy<McpClient> _instance = new Lazy<McpClient>(() => new McpClient());
        public static McpClient Instance => _instance.Value;
        private readonly Dictionary<string, McpServerHost> _servers = new Dictionary<string, McpServerHost>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, LSPClient> _connections = new Dictionary<string, LSPClient>();
        public Action<string> OnServerChanged { get; set; }
        private McpClient() { }

        public void RegisterServer(string name, string command)
        {
            var server = new McpServerHost { Name = name, Command = command };
            _servers[name] = server;
            OnServerChanged?.Invoke(name);
        }

        public void StartServer(string name)
        {
            if (!_servers.TryGetValue(name, out var server)) return;
            var client = new LSPClient(server.Command);
            client.Start();
            _connections[name] = client;
            server.IsRunning = true;
            OnServerChanged?.Invoke(name);
            // 初始化后获取工具列表
            client.OnNotification += msg =>
            {
                if (msg.Method == "tools/list")
                {
                    try { server.Tools = System.Text.Json.JsonSerializer.Deserialize<List<McpTool>>(msg.Result?.ToString() ?? "[]") ?? new List<McpTool>(); }
                    catch { }
                }
            };
        }

        public List<McpServerHost> GetServers() => _servers.Values.ToList();
        public List<McpTool> GetAllTools() => _servers.Values.Where(s => s.IsRunning).SelectMany(s => s.Tools).ToList();
        public void StopServer(string name) { if (_connections.TryGetValue(name, out var client)) { client.Stop(); _connections.Remove(name); if (_servers.ContainsKey(name)) _servers[name].IsRunning = false; OnServerChanged?.Invoke(name); } }
    }

    /// <summary>MCP 管理窗口。对应 VS Code 的 MCP 管理面板。</summary>
    public sealed class McpManagerWindow : Window
    {
        private readonly ListBox _serverList;
        private readonly ListBox _toolList;
        public McpManagerWindow()
        {
            Title = "MCP 服务器管理"; Width = 700; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var sHeader = new TextBlock { Text = "服务器", FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(8) }; IdeTheme.Fore(sHeader); Grid.SetColumn(sHeader, 0); Grid.SetRow(sHeader, 0); grid.Children.Add(sHeader);
            var tHeader = new TextBlock { Text = "工具", FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(8) }; IdeTheme.Fore(tHeader); Grid.SetColumn(tHeader, 1); Grid.SetRow(tHeader, 0); grid.Children.Add(tHeader);

            _serverList = new ListBox { FontSize = 12 }; IdeTheme.Bind(_serverList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            Grid.SetColumn(_serverList, 0); Grid.SetRow(_serverList, 1); grid.Children.Add(_serverList);
            _toolList = new ListBox { FontSize = 12 }; IdeTheme.Bind(_toolList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            Grid.SetColumn(_toolList, 1); Grid.SetRow(_toolList, 1); grid.Children.Add(_toolList);

            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
            var btnAdd = new Button { Content = "+ 添加服务器", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnStart = new Button { Content = "启动", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnStop = new Button { Content = "停止", Padding = new Thickness(8, 2, 8, 2) };
            toolbar.Children.Add(btnAdd); toolbar.Children.Add(btnStart); toolbar.Children.Add(btnStop);
            Grid.SetColumnSpan(toolbar, 2); Grid.SetRow(toolbar, 2); grid.Children.Add(toolbar);

            btnAdd.Click += (s, e) => AddServer();
            btnStart.Click += (s, e) => { int idx = _serverList.SelectedIndex; var servers = McpClient.Instance.GetServers(); if (idx >= 0 && idx < servers.Count) McpClient.Instance.StartServer(servers[idx].Name); Refresh(); };
            btnStop.Click += (s, e) => { int idx = _serverList.SelectedIndex; var servers = McpClient.Instance.GetServers(); if (idx >= 0 && idx < servers.Count) McpClient.Instance.StopServer(servers[idx].Name); Refresh(); };

            Content = grid;
            Refresh();
        }

        private void AddServer()
        {
            var win = new Window { Title = "添加 MCP 服务器", Width = 400, Height = 150, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this };
            IdeTheme.Apply(win);
            var panel = new StackPanel { Margin = new Thickness(16) };
            var nameBox = new TextBox { Margin = new Thickness(0, 0, 0, 8) }; nameBox.Text = "server-name";
            var cmdBox = new TextBox { Margin = new Thickness(0, 0, 0, 8) }; cmdBox.Text = "node server.js";
            var btn = new Button { Content = "添加", Padding = new Thickness(12, 2, 12, 2), HorizontalAlignment = HorizontalAlignment.Left };
            btn.Click += (s, e) => { if (!string.IsNullOrEmpty(nameBox.Text) && !string.IsNullOrEmpty(cmdBox.Text)) { McpClient.Instance.RegisterServer(nameBox.Text, cmdBox.Text); Refresh(); win.Close(); } };
            panel.Children.Add(nameBox); panel.Children.Add(cmdBox); panel.Children.Add(btn);
            win.Content = panel; win.ShowDialog();
        }

        private void Refresh()
        {
            _serverList.Items.Clear(); _toolList.Items.Clear();
            foreach (var s in McpClient.Instance.GetServers()) _serverList.Items.Add((s.IsRunning ? "● " : "○ ") + s.Name);
            foreach (var t in McpClient.Instance.GetAllTools()) _toolList.Items.Add(t.Name + " — " + t.Description);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  193. Chat Service 聊天服务 — 参考: workbench/contrib/chat/
    //  VS Code: AI chat panel for conversation with AI.
    // ════════════════════════════════════════════════════════════════

    public sealed class ChatMessage
    {
        public string Role { get; set; } = "user"; // "user" | "assistant"
        public string Content { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    /// <summary>
    /// 聊天窗口。对应 VS Code 的 ChatView。
    /// AI 对话面板。
    /// </summary>
    public sealed class ChatWindow : Window
    {
        private readonly ListBox _messages;
        private readonly TextBox _input;
        private readonly List<ChatMessage> _history = new List<ChatMessage>();
        public Func<string, List<ChatMessage>, string> ResponseProvider { get; set; }

        public ChatWindow()
        {
            Title = "AI 聊天"; Width = 600; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);

            var panel = new DockPanel { Margin = new Thickness(8) };
            _messages = new ListBox { FontSize = 13 }; IdeTheme.Bind(_messages, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            DockPanel.SetDock(_messages, Dock.Top); panel.Children.Add(_messages);

            var inputPanel = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var btnSend = new Button { Content = "发送", Padding = new Thickness(12, 4, 12, 4) };
            DockPanel.SetDock(btnSend, Dock.Right); inputPanel.Children.Add(btnSend);
            _input = new TextBox { FontSize = 13, Padding = new Thickness(4), Margin = new Thickness(0, 0, 8, 0) };
            IdeTheme.Bind(_input, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_input);
            inputPanel.Children.Add(_input);
            panel.Children.Add(inputPanel);
            Content = panel;

            btnSend.Click += (s, e) => SendMessage();
            _input.KeyDown += (s, e) => { if (e.Key == Key.Enter) SendMessage(); };
            _input.Focus();
        }

        private void SendMessage()
        {
            string text = _input.Text.Trim();
            if (string.IsNullOrEmpty(text)) return;
            _history.Add(new ChatMessage { Role = "user", Content = text });
            _messages.Items.Add("你: " + text);
            _input.Clear();
            _input.Focus();

            string response = ResponseProvider?.Invoke(text, _history) ?? "（AI 服务未配置）";
            _history.Add(new ChatMessage { Role = "assistant", Content = response });
            _messages.Items.Add("AI: " + response);
            _messages.ScrollIntoView(_messages.Items[_messages.Items.Count - 1]);
        }

        public void AddMessage(ChatMessage msg) { _history.Add(msg); _messages.Items.Add((msg.Role == "user" ? "你: " : "AI: ") + msg.Content); }
    }

    // ════════════════════════════════════════════════════════════════
    //  194. Inline Chat 内联聊天 — 参考: workbench/contrib/inlineChat/
    //  VS Code: AI chat inline in the editor (Ctrl+I).
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 内联聊天控制器。对应 VS Code 的 InlineChatBridge。
    /// 在编辑器内弹出 AI 对话框。
    /// </summary>
    public sealed class InlineChatBridge
    {
        private readonly TextEditor _editor;
        private readonly Popup _popup;
        private readonly TextBox _input;
        public Func<string, string, string> ResponseProvider { get; set; }

        public InlineChatBridge(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _popup = new Popup { Placement = PlacementMode.Bottom, PlacementTarget = editor.TextArea, StaysOpen = false, AllowsTransparency = true, Width = 400 };
            var border = new Border { Padding = new Thickness(8) }; IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.PanelKey);
            var panel = new StackPanel();
            var label = new TextBlock { Text = "AI 内联编辑 — 输入指令", FontSize = 11, Opacity = 0.7, Margin = new Thickness(0, 0, 0, 4) };
            IdeTheme.ForeDim(label); panel.Children.Add(label);
            _input = new TextBox { FontSize = 13, Padding = new Thickness(4) };
            IdeTheme.Bind(_input, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_input);
            _input.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { Execute(); e.Handled = true; }
                if (e.Key == Key.Escape) { _popup.IsOpen = false; e.Handled = true; }
            };
            panel.Children.Add(_input);
            border.Child = panel; _popup.Child = border;
        }

        public void Trigger()
        {
            _input.Clear();
            _popup.IsOpen = true;
            _input.Focus();
        }

        private void Execute()
        {
            string instruction = _input.Text.Trim();
            if (string.IsNullOrEmpty(instruction)) { _popup.IsOpen = false; return; }
            var sel = _editor.TextArea.Selection;
            string selectedText = sel.IsEmpty ? _editor.Document.Text : sel.GetText();
            string response = ResponseProvider?.Invoke(instruction, selectedText) ?? "";
            if (!string.IsNullOrEmpty(response))
            {
                if (sel.IsEmpty) _editor.Document.Text = response;
                else _editor.Document.Replace(sel.Segments.First().StartOffset, sel.GetText().Length, response);
                NotificationService.Instance.Info("AI 已修改代码");
            }
            _popup.IsOpen = false;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  195. Remote Coding Agent 远程编码代理 — 参考: workbench/contrib/remoteCodingAgents/
    //  VS Code: delegate coding tasks to remote AI agents.
    // ════════════════════════════════════════════════════════════════

    public sealed class CodingAgent
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Provider { get; set; } = "openai";
        public string Status { get; set; } = "idle"; // "idle" | "working" | "done" | "error"
        public string Task { get; set; }
        public string Result { get; set; }
        public DateTime StartedAt { get; set; }
    }

    /// <summary>
    /// 远程编码代理服务。对应 VS Code 的 RemoteCodingAgentService。
    /// </summary>
    public sealed class RemoteCodingAgentService
    {
        private static readonly Lazy<RemoteCodingAgentService> _instance = new Lazy<RemoteCodingAgentService>(() => new RemoteCodingAgentService());
        public static RemoteCodingAgentService Instance => _instance.Value;
        private readonly List<CodingAgent> _agents = new List<CodingAgent>();
        public Action OnAgentChanged { get; set; }
        private RemoteCodingAgentService() { }

        public CodingAgent StartAgent(string task, string provider = "openai")
        {
            var agent = new CodingAgent { Id = Guid.NewGuid().ToString("N").Substring(0, 8), Name = "Agent-" + (_agents.Count + 1), Provider = provider, Status = "working", Task = task, StartedAt = DateTime.Now };
            _agents.Add(agent);
            OnAgentChanged?.Invoke();
            // 模拟异步执行
            Task.Run(async () =>
            {
                await Task.Delay(2000);
                agent.Status = "done";
                agent.Result = "已完成任务: " + task;
                Application.Current?.Dispatcher.Invoke(() => OnAgentChanged?.Invoke());
            });
            return agent;
        }

        public List<CodingAgent> GetAgents() => _agents.ToList();
        public void RemoveAgent(string id) { _agents.RemoveAll(a => a.Id == id); OnAgentChanged?.Invoke(); }
    }

    /// <summary>远程编码代理窗口。</summary>
    public sealed class RemoteCodingAgentWindow : Window
    {
        private readonly ListBox _agentList;
        private readonly TextBox _taskInput;
        public RemoteCodingAgentWindow()
        {
            Title = "远程编码代理"; Width = 600; Height = 450;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);

            var panel = new DockPanel { Margin = new Thickness(8) };
            var inputPanel = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var btnStart = new Button { Content = "启动", Padding = new Thickness(12, 4, 12, 4) };
            DockPanel.SetDock(btnStart, Dock.Right); inputPanel.Children.Add(btnStart);
            _taskInput = new TextBox { FontSize = 13, Padding = new Thickness(4), Margin = new Thickness(0, 0, 8, 0) };
            IdeTheme.Bind(_taskInput, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_taskInput);
            inputPanel.Children.Add(_taskInput);
            DockPanel.SetDock(inputPanel, Dock.Top); panel.Children.Add(inputPanel);

            _agentList = new ListBox { FontSize = 12 }; IdeTheme.Bind(_agentList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            panel.Children.Add(_agentList); Content = panel;

            btnStart.Click += (s, e) =>
            {
                string task = _taskInput.Text.Trim();
                if (!string.IsNullOrEmpty(task)) { RemoteCodingAgentService.Instance.StartAgent(task); _taskInput.Clear(); Refresh(); }
            };
            RemoteCodingAgentService.Instance.OnAgentChanged = Refresh;
            Refresh();
        }

        private void Refresh()
        {
            _agentList.Items.Clear();
            foreach (var a in RemoteCodingAgentService.Instance.GetAgents())
            {
                string icon = a.Status == "working" ? "🔄" : a.Status == "done" ? "✅" : a.Status == "error" ? "❌" : "⏸";
                _agentList.Items.Add(icon + " " + a.Name + " — " + a.Task + (a.Result != null ? " → " + a.Result : ""));
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  196. Speech Service 语音服务 — 参考: workbench/contrib/speech/
    //  VS Code: speech-to-text and text-to-speech.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 语音服务。对应 VS Code 的 SpeechService。
    /// 语音输入和朗读。
    /// </summary>
    public sealed class SpeechService
    {
        private static readonly Lazy<SpeechService> _instance = new Lazy<SpeechService>(() => new SpeechService());
        public static SpeechService Instance => _instance.Value;
        public bool IsListening { get; private set; }
        public bool IsSpeaking { get; private set; }
        public Action<string> OnRecognized { get; set; }
        private SpeechService() { }

        public void StartListening()
        {
            if (IsListening) return;
            IsListening = true;
            NotificationService.Instance.Info("语音输入已启动（模拟）");
            // 实际需要集成 System.Speech 或 Windows.Media.SpeechRecognition
        }

        public void StopListening() { IsListening = false; }

        public void Speak(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            IsSpeaking = true;
            // 实际需要集成 System.Speech.Synthesis
            NotificationService.Instance.Info("语音朗读: " + text.Substring(0, Math.Min(50, text.Length)) + "...");
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (s, e) => { timer.Stop(); IsSpeaking = false; };
            timer.Start();
        }

        public void StopSpeaking() { IsSpeaking = false; }
    }

    // ════════════════════════════════════════════════════════════════
    //  197. Agents Voice 代理语音 — 参考: workbench/contrib/agentsVoice/
    //  VS Code: voice interface for AI agents.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 代理语音服务。对应 VS Code 的 AgentsVoiceService。
    /// 为 AI 代理提供语音接口。
    /// </summary>
    public sealed class AgentsVoiceService
    {
        private static readonly Lazy<AgentsVoiceService> _instance = new Lazy<AgentsVoiceService>(() => new AgentsVoiceService());
        public static AgentsVoiceService Instance => _instance.Value;
        public bool Enabled { get; set; } = false;
        public bool AutoSpeak { get; set; } = true;
        private AgentsVoiceService() { }

        public void OnAgentResponse(string agentName, string response)
        {
            if (Enabled && AutoSpeak) SpeechService.Instance.Speak(agentName + " 说: " + response);
        }

        public void OnAgentStart(string task)
        {
            if (Enabled && AutoSpeak) SpeechService.Instance.Speak("开始任务: " + task);
        }

        public void OnAgentComplete(string task, string result)
        {
            if (Enabled && AutoSpeak) SpeechService.Instance.Speak("任务完成: " + result);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  198. Welcome Agent Sessions 代理会话欢迎 — 参考: workbench/contrib/welcomeAgentSessions/
    //  VS Code: welcome panel for agent sessions.
    // ════════════════════════════════════════════════════════════════

    public sealed class AgentSession
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public DateTime CreatedAt { get; set; }
        public string Summary { get; set; }
        public List<ChatMessage> Messages { get; set; } = new List<ChatMessage>();
    }

    public sealed class AgentSessionManager
    {
        private static readonly Lazy<AgentSessionManager> _instance = new Lazy<AgentSessionManager>(() => new AgentSessionManager());
        public static AgentSessionManager Instance => _instance.Value;
        private readonly List<AgentSession> _sessions = new List<AgentSession>();
        public Action OnChanged { get; set; }
        private AgentSessionManager() { }

        public AgentSession CreateSession(string name = null)
        {
            var session = new AgentSession { Id = Guid.NewGuid().ToString("N").Substring(0, 8), Name = name ?? "会话 " + (_sessions.Count + 1), CreatedAt = DateTime.Now };
            _sessions.Add(session); OnChanged?.Invoke();
            return session;
        }

        public List<AgentSession> GetSessions() => _sessions.OrderByDescending(s => s.CreatedAt).ToList();
        public AgentSession Get(string id) => _sessions.FirstOrDefault(s => s.Id == id);
        public void Delete(string id) { _sessions.RemoveAll(s => s.Id == id); OnChanged?.Invoke(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  199. Welcome Banner 欢迎横幅 — 参考: workbench/contrib/welcomeBanner/
    //  VS Code: welcome banner with tips and news.
    // ════════════════════════════════════════════════════════════════

    public sealed class WelcomeBanner
    {
        public string Title { get; set; }
        public string Message { get; set; }
        public string ActionLabel { get; set; }
        public Action OnAction { get; set; }
        public DateTime ShownAt { get; set; } = DateTime.Now;
    }

    /// <summary>欢迎横幅服务。对应 VS Code 的 WelcomeBannerService。</summary>
    public sealed class WelcomeBannerService
    {
        private static readonly Lazy<WelcomeBannerService> _instance = new Lazy<WelcomeBannerService>(() => new WelcomeBannerService());
        public static WelcomeBannerService Instance => _instance.Value;
        private readonly List<WelcomeBanner> _banners = new List<WelcomeBanner>();
        private WelcomeBannerService() { }

        public void ShowBanner(string title, string message, string actionLabel = null, Action action = null)
        {
            var banner = new WelcomeBanner { Title = title, Message = message, ActionLabel = actionLabel, OnAction = action };
            _banners.Add(banner);
            NotificationCenter.Instance.ShowToast(title + ": " + message);
        }

        public List<WelcomeBanner> GetBanners() => _banners.ToList();
        public void Clear() { _banners.Clear(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  200. REPL Notebook — 参考: workbench/contrib/replNotebook/
    //  VS Code: REPL-style notebook for interactive evaluation.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// REPL 笔记本窗口。对应 VS Code 的 ReplNotebookEditor。
    /// 交互式求值环境。
    /// </summary>
    public sealed class ReplNotebookWindow : Window
    {
        private readonly TextEditor _output;
        private readonly TextBox _input;
        private readonly StringBuilder _history = new StringBuilder();
        private readonly List<string> _cmdHistory = new List<string>();
        private int _histIdx = -1;
        public Func<string, string> Evaluator { get; set; }

        public ReplNotebookWindow(string language = "LISP")
        {
            Title = "REPL — " + language; Width = 800; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);

            var panel = new DockPanel { Margin = new Thickness(4) };
            _output = new TextEditor { FontFamily = new FontFamily("Consolas"), FontSize = 12, IsReadOnly = true, ShowLineNumbers = false };
            IdeTheme.Bind(_output, TextEditor.BackgroundProperty, IdeTheme.BackgroundKey);
            DockPanel.SetDock(_output, Dock.Top); panel.Children.Add(_output);

            _input = new TextBox { FontFamily = new FontFamily("Consolas"), FontSize = 12, Padding = new Thickness(4), Tag = "REPL Input" };
            IdeTheme.Bind(_input, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_input);
            _input.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { Evaluate(); e.Handled = true; }
                else if (e.Key == Key.Up) { if (_histIdx > 0) { _histIdx--; _input.Text = _cmdHistory[_histIdx]; } e.Handled = true; }
                else if (e.Key == Key.Down) { if (_histIdx < _cmdHistory.Count - 1) { _histIdx++; _input.Text = _cmdHistory[_histIdx]; } else { _input.Clear(); } e.Handled = true; }
            };
            panel.Children.Add(_input);
            Content = panel;

            AppendOutput(language + " REPL 环境\n输入表达式按 Enter 执行，↑↓ 浏览历史\n\n");
            _input.Focus();
        }

        private void Evaluate()
        {
            string input = _input.Text.Trim();
            if (string.IsNullOrEmpty(input)) return;
            _cmdHistory.Add(input); _histIdx = _cmdHistory.Count;
            AppendOutput("> " + input + "\n");
            try { string result = Evaluator?.Invoke(input) ?? "(无结果)"; AppendOutput(result + "\n\n"); }
            catch (Exception ex) { AppendOutput("错误: " + ex.Message + "\n\n"); }
            _input.Clear(); _input.Focus();
        }

        public void AppendOutput(string text) { _history.Append(text); _output.Text = _history.ToString(); _output.ScrollToEnd(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  201. Welcome Getting Started — 参考: workbench/contrib/welcomeGettingStarted/
    //  VS Code: getting started page with interactive tutorials.
    // ════════════════════════════════════════════════════════════════

    public sealed class GettingStartedItem
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string Category { get; set; }
        public string Icon { get; set; }
        public Action OnActivate { get; set; }
    }

    public sealed class GettingStartedWindow : Window
    {
        private readonly ListBox _itemList;
        private readonly TextBlock _detailTitle;
        private readonly TextBlock _detailDesc;
        private readonly List<GettingStartedItem> _items;

        public GettingStartedWindow()
        {
            Title = "入门指南"; Width = 700; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            _items = new List<GettingStartedItem>();

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _itemList = new ListBox { FontSize = 12 }; IdeTheme.Bind(_itemList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            _itemList.SelectionChanged += (s, e) => { int idx = _itemList.SelectedIndex; if (idx >= 0 && idx < _items.Count) { _detailTitle.Text = _items[idx].Title; _detailDesc.Text = _items[idx].Description; _items[idx].OnActivate?.Invoke(); } };
            Grid.SetColumn(_itemList, 0); grid.Children.Add(_itemList);

            var rightPanel = new DockPanel { Margin = new Thickness(16) };
            _detailTitle = new TextBlock { FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) };
            IdeTheme.Fore(_detailTitle); DockPanel.SetDock(_detailTitle, Dock.Top); rightPanel.Children.Add(_detailTitle);
            _detailDesc = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap };
            IdeTheme.Fore(_detailDesc); rightPanel.Children.Add(_detailDesc);
            Grid.SetColumn(rightPanel, 1); grid.Children.Add(rightPanel);

            Content = grid;
            LoadItems();
        }

        private void LoadItems()
        {
            _items.Add(new GettingStartedItem { Id = "start", Title = "开始使用", Description = "了解 FreePress IDE 的基本操作和界面布局。\n\n快捷键:\nCtrl+N 新建\nCtrl+O 打开\nCtrl+S 保存\nCtrl+Shift+P 命令面板", Category = "基础", Icon = "🚀" });
            _items.Add(new GettingStartedItem { Id = "editor", Title = "编辑器技巧", Description = "掌握编辑器的高级功能。\n\nCtrl+Space 代码补全\nF12 转到定义\nShift+F12 查找引用\nCtrl+. 代码操作\nCtrl+Shift+O 符号导航", Category = "编辑", Icon = "✏️" });
            _items.Add(new GettingStartedItem { Id = "git", Title = "Git 集成", Description = "使用内置 Git 管理器进行版本控制。\n\n暂存、提交、分支管理\n文件历史与差异对比\n内联冲突解决", Category = "Git", Icon = "🔀" });
            _items.Add(new GettingStartedItem { Id = "ai", Title = "AI 辅助", Description = "使用 AI 功能提升编码效率。\n\nCtrl+I 内联 AI 对话\nCtrl+Space AI 补全\n聊天面板提问", Category = "AI", Icon = "🤖" });
            _items.Add(new GettingStartedItem { Id = "themes", Title = "主题与个性化", Description = "自定义 IDE 外观。\n\n设置 → 主题选择\n字体大小调整\n图标主题\n快捷键自定义", Category = "个性化", Icon = "🎨" });
            _items.Add(new GettingStartedItem { Id = "extensions", Title = "扩展生态", Description = "安装扩展增强功能。\n\nCtrl+Shift+X 打开扩展面板\n搜索并安装\n管理已安装扩展", Category = "扩展", Icon = "🧩" });

            foreach (var item in _items) _itemList.Items.Add(item.Icon + "  " + item.Title);
            if (_items.Count > 0) _itemList.SelectedIndex = 0;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  202. Welcome Onboarding — 参考: workbench/contrib/welcomeOnboarding/
    // ════════════════════════════════════════════════════════════════

    public sealed class WelcomeOnboardingWindow : Window
    {
        public Action<string> OnLanguageSelected { get; set; }
        public Action<string> OnThemeSelected { get; set; }
        public Action OnComplete { get; set; }
        private int _step = 0;
        private readonly StackPanel _contentPanel;

        public WelcomeOnboardingWindow()
        {
            Title = "FreePress IDE 设置"; Width = 500; Height = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new DockPanel { Margin = new Thickness(24) };
            var title = new TextBlock { Text = "欢迎设置", FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 16) };
            IdeTheme.Fore(title); DockPanel.SetDock(title, Dock.Top); panel.Children.Add(title);
            _contentPanel = new StackPanel();
            panel.Children.Add(_contentPanel);
            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var btnSkip = new Button { Content = "跳过", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
            var btnNext = new Button { Content = "下一步 →", Padding = new Thickness(12, 4, 12, 4) };
            btnSkip.Click += (s, e) => { OnComplete?.Invoke(); Close(); };
            btnNext.Click += (s, e) => { _step++; if (_step >= 3) { OnComplete?.Invoke(); Close(); } else ShowStep(); };
            btnPanel.Children.Add(btnSkip); btnPanel.Children.Add(btnNext);
            DockPanel.SetDock(btnPanel, Dock.Bottom); panel.Children.Add(btnPanel);
            Content = panel;
            ShowStep();
        }

        private void ShowStep()
        {
            _contentPanel.Children.Clear();
            if (_step == 0) { var tb = new TextBlock { Text = "选择你的语言", FontSize = 14, Margin = new Thickness(0, 0, 0, 8) }; IdeTheme.Fore(tb); _contentPanel.Children.Add(tb); var cb = new ComboBox { FontSize = 13, Width = 200 }; cb.Items.Add("简体中文"); cb.Items.Add("English"); cb.SelectedIndex = 0; cb.SelectionChanged += (s, e) => OnLanguageSelected?.Invoke(cb.SelectedIndex == 0 ? "zh-CN" : "en-US"); _contentPanel.Children.Add(cb); }
            else if (_step == 1) { var tb = new TextBlock { Text = "选择主题", FontSize = 14, Margin = new Thickness(0, 0, 0, 8) }; IdeTheme.Fore(tb); _contentPanel.Children.Add(tb); var cb = new ComboBox { FontSize = 13, Width = 200 }; cb.Items.Add("深色"); cb.Items.Add("浅色"); cb.Items.Add("高对比度"); cb.SelectedIndex = 0; cb.SelectionChanged += (s, e) => OnThemeSelected?.Invoke(cb.SelectedIndex == 0 ? "dark" : cb.SelectedIndex == 1 ? "light" : "hc"); _contentPanel.Children.Add(cb); }
            else if (_step == 2) { var tb1 = new TextBlock { Text = "配置完成!", FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) }; IdeTheme.Fore(tb1); _contentPanel.Children.Add(tb1); var tb2 = new TextBlock { Text = "FreePress IDE 已准备好使用。\n\n你可以随时在设置中修改这些选项。", FontSize = 13, TextWrapping = TextWrapping.Wrap }; IdeTheme.Fore(tb2); _contentPanel.Children.Add(tb2); }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  203. Welcome Views — 参考: workbench/contrib/welcomeViews/
    // ════════════════════════════════════════════════════════════════

    public sealed class WelcomeViewsProvider
    {
        private static readonly Lazy<WelcomeViewsProvider> _instance = new Lazy<WelcomeViewsProvider>(() => new WelcomeViewsProvider());
        public static WelcomeViewsProvider Instance => _instance.Value;
        private readonly List<(string id, string title, Func<UIElement> createView)> _views = new List<(string, string, Func<UIElement>)>();
        private WelcomeViewsProvider() { }

        public void RegisterView(string id, string title, Func<UIElement> createView) { _views.Add((id, title, createView)); }
        public List<(string id, string title, Func<UIElement> createView)> GetViews() => _views.ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  204. Edit Telemetry 编辑遥测 — 参考: workbench/contrib/editTelemetry/
    // ════════════════════════════════════════════════════════════════

    public sealed class EditTelemetryService
    {
        private static readonly Lazy<EditTelemetryService> _instance = new Lazy<EditTelemetryService>(() => new EditTelemetryService());
        public static EditTelemetryService Instance => _instance.Value;
        private readonly Dictionary<string, int> _editCounts = new Dictionary<string, int>();
        private readonly Dictionary<string, TimeSpan> _durations = new Dictionary<string, TimeSpan>();
        private readonly Stopwatch _sessionTimer = new Stopwatch();
        private EditTelemetryService() { _sessionTimer.Start(); }

        public void TrackEdit(string fileType) { _editCounts[fileType] = _editCounts.GetValueOrDefault(fileType) + 1; TelemetryService.Instance.TrackEvent("edit", new Dictionary<string, object> { { "fileType", fileType } }); }
        public void TrackSave(string fileType) { TelemetryService.Instance.TrackEvent("save", new Dictionary<string, object> { { "fileType", fileType } }); }
        public void TrackCompletion() { TelemetryService.Instance.TrackEvent("completion.accept"); }
        public Dictionary<string, int> GetEditCounts() => new Dictionary<string, int>(_editCounts);
        public TimeSpan SessionDuration => _sessionTimer.Elapsed;
    }

    // ════════════════════════════════════════════════════════════════
    //  205. Keybindings Export 快捷键导出 — 参考: workbench/contrib/keybindingsExport/
    // ════════════════════════════════════════════════════════════════

    public sealed class KeybindingsExportService
    {
        private static readonly Lazy<KeybindingsExportService> _instance = new Lazy<KeybindingsExportService>(() => new KeybindingsExportService());
        public static KeybindingsExportService Instance => _instance.Value;
        private KeybindingsExportService() { }

        public void ExportToJson(List<(string command, string keybinding)> bindings, string filePath)
        {
            var sb = new StringBuilder("[\n");
            for (int i = 0; i < bindings.Count; i++)
            {
                sb.AppendLine("  {");
                sb.AppendLine("    \"command\": \"" + bindings[i].command + "\",");
                sb.AppendLine("    \"key\": \"" + bindings[i].keybinding + "\"");
                sb.Append("  }" + (i < bindings.Count - 1 ? "," : "") + "\n");
            }
            sb.Append("]");
            try { File.WriteAllText(filePath, sb.ToString()); NotificationService.Instance.Info("快捷键已导出: " + filePath); } catch { }
        }

        public void ExportToCsv(List<(string command, string keybinding)> bindings, string filePath)
        {
            var sb = new StringBuilder("Command,Keybinding\n");
            foreach (var b in bindings) sb.AppendLine(b.command + "," + b.keybinding);
            try { File.WriteAllText(filePath, sb.ToString()); NotificationService.Instance.Info("快捷键已导出(CSV): " + filePath); } catch { }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  206. Remote Tunnel 远程隧道 — 参考: workbench/contrib/remoteTunnel/
    // ════════════════════════════════════════════════════════════════

    public sealed class RemoteTunnelService
    {
        private static readonly Lazy<RemoteTunnelService> _instance = new Lazy<RemoteTunnelService>(() => new RemoteTunnelService());
        public static RemoteTunnelService Instance => _instance.Value;
        public bool IsConnected { get; private set; }
        public string TunnelUrl { get; private set; }
        public Action OnConnectionChanged { get; set; }
        private RemoteTunnelService() { }

        public async void Connect(string token = null)
        {
            await Task.Delay(500); // 模拟连接
            IsConnected = true;
            TunnelUrl = "https://tunnel-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".freepress.dev";
            OnConnectionChanged?.Invoke();
            NotificationService.Instance.Info("远程隧道已连接: " + TunnelUrl);
        }

        public void Disconnect() { IsConnected = false; TunnelUrl = null; OnConnectionChanged?.Invoke(); NotificationService.Instance.Info("远程隧道已断开"); }
    }

    // ════════════════════════════════════════════════════════════════
    //  207. GitHub Integration GitHub 集成 — 参考: workbench/contrib/github/
    // ════════════════════════════════════════════════════════════════

    public sealed class GitHubService
    {
        private static readonly Lazy<GitHubService> _instance = new Lazy<GitHubService>(() => new GitHubService());
        public static GitHubService Instance => _instance.Value;
        public bool IsAuthenticated { get; private set; }
        public string UserName { get; private set; }
        private GitHubService() { }

        public void Authenticate(string token)
        {
            if (string.IsNullOrEmpty(token)) { NotificationService.Instance.Info("请输入 GitHub Token"); return; }
            IsAuthenticated = true;
            UserName = "user-" + token.Substring(0, Math.Min(4, token.Length));
            AuthenticationService.Instance.AddSession(new AuthSession { Id = "github", ProviderId = "github", AccessToken = token, AccountName = UserName, Label = "GitHub" });
            NotificationService.Instance.Info("GitHub 认证成功: " + UserName);
        }

        public void OpenPullRequests(string repo) { ExternalUriOpener.Open("https://github.com/" + repo + "/pulls"); }
        public void OpenIssues(string repo) { ExternalUriOpener.Open("https://github.com/" + repo + "/issues"); }
        public void OpenRepo(string repo) { ExternalUriOpener.Open("https://github.com/" + repo); }
    }

    /// <summary>GitHub 集成窗口。</summary>
    public sealed class GitHubWindow : Window
    {
        public GitHubWindow()
        {
            Title = "GitHub"; Width = 500; Height = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new StackPanel { Margin = new Thickness(16) };
            var title = new TextBlock { Text = "GitHub 集成", FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 16) };
            IdeTheme.Fore(title); panel.Children.Add(title);

            var authStatus = new TextBlock { Text = GitHubService.Instance.IsAuthenticated ? "已登录: " + GitHubService.Instance.UserName : "未登录", FontSize = 12, Opacity = 0.7, Margin = new Thickness(0, 0, 0, 12) };
            IdeTheme.ForeDim(authStatus); panel.Children.Add(authStatus);

            var tokenLabel = new TextBlock { Text = "Personal Access Token:", FontSize = 12, Margin = new Thickness(0, 0, 0, 4) }; IdeTheme.Fore(tokenLabel); panel.Children.Add(tokenLabel);
            var tokenBox = new PasswordBox { FontSize = 12, Margin = new Thickness(0, 0, 0, 12) }; IdeTheme.Bind(tokenBox, PasswordBox.BackgroundProperty, IdeTheme.BackgroundKey); panel.Children.Add(tokenBox);

            var btnAuth = new Button { Content = "认证", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 0, 12) };
            btnAuth.Click += (s, e) => { if (!string.IsNullOrEmpty(tokenBox.Password)) GitHubService.Instance.Authenticate(tokenBox.Password); };
            panel.Children.Add(btnAuth);

            var repoLabel = new TextBlock { Text = "仓库 (owner/repo):", FontSize = 12, Margin = new Thickness(0, 0, 0, 4) }; IdeTheme.Fore(repoLabel); panel.Children.Add(repoLabel);
            var repoBox = new TextBox { FontSize = 12, Margin = new Thickness(0, 0, 0, 12) }; IdeTheme.Bind(repoBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(repoBox); panel.Children.Add(repoBox);

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal };
            var btnRepo = new Button { Content = "打开仓库", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnPRs = new Button { Content = "Pull Requests", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnIssues = new Button { Content = "Issues", Padding = new Thickness(8, 2, 8, 2) };
            btnRepo.Click += (s, e) => { if (!string.IsNullOrEmpty(repoBox.Text)) GitHubService.Instance.OpenRepo(repoBox.Text); };
            btnPRs.Click += (s, e) => { if (!string.IsNullOrEmpty(repoBox.Text)) GitHubService.Instance.OpenPullRequests(repoBox.Text); };
            btnIssues.Click += (s, e) => { if (!string.IsNullOrEmpty(repoBox.Text)) GitHubService.Instance.OpenIssues(repoBox.Text); };
            btnPanel.Children.Add(btnRepo); btnPanel.Children.Add(btnPRs); btnPanel.Children.Add(btnIssues);
            panel.Children.Add(btnPanel);

            Content = panel;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  208. Modern UI Service 现代 UI — 参考: workbench/contrib/modernUI/
    // ════════════════════════════════════════════════════════════════

    public sealed class ModernUIService
    {
        private static readonly Lazy<ModernUIService> _instance = new Lazy<ModernUIService>(() => new ModernUIService());
        public static ModernUIService Instance => _instance.Value;
        public bool RoundedCorners { get; set; } = true;
        public bool Animations { get; set; } = true;
        public double AnimationSpeed { get; set; } = 200;
        public ModernUIService() { }

        public void ApplyModernStyle(Window window)
        {
            if (RoundedCorners)
            {
                // 应用圆角样式
                window.Resources["CornerRadius"] = new CornerRadius(8);
            }
        }

        public DoubleAnimation CreateFadeIn() => new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(AnimationSpeed));
        public DoubleAnimation CreateFadeOut() => new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(AnimationSpeed));
    }

    // ════════════════════════════════════════════════════════════════
    //  209. Sash Service 分隔条 — 参考: workbench/contrib/sash/
    // ════════════════════════════════════════════════════════════════

    public sealed class SashService
    {
        private static readonly Lazy<SashService> _instance = new Lazy<SashService>(() => new SashService());
        public static SashService Instance => _instance.Value;
        private readonly Dictionary<string, double> _sashSizes = new Dictionary<string, double>();
        public Action<string, double> OnSashChanged { get; set; }
        private SashService() { }

        public double GetSize(string id, double defaultSize = 200) => _sashSizes.TryGetValue(id, out var s) ? s : defaultSize;
        public void SetSize(string id, double size) { _sashSizes[id] = size; OnSashChanged?.Invoke(id, size); }
        public void Reset(string id) { _sashSizes.Remove(id); OnSashChanged?.Invoke(id, 200); }
    }

    // ════════════════════════════════════════════════════════════════
    //  210. List Service 列表服务 — 参考: workbench/contrib/list/
    // ════════════════════════════════════════════════════════════════

    public sealed class ListService
    {
        private static readonly Lazy<ListService> _instance = new Lazy<ListService>(() => new ListService());
        public static ListService Instance => _instance.Value;
        private ListService() { }

        public List<T> Filter<T>(IEnumerable<T> items, Func<T, bool> predicate) => items.Where(predicate).ToList();
        public List<T> Sort<T>(IEnumerable<T> items, Comparison<T> comparison) { var list = items.ToList(); list.Sort(comparison); return list; }
        public List<T> Paginate<T>(IEnumerable<T> items, int page, int pageSize) => items.Skip((page - 1) * pageSize).Take(pageSize).ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  211. Browser View 浏览器视图 — 参考: workbench/contrib/browserView/
    // ════════════════════════════════════════════════════════════════

    public sealed class BrowserViewWindow : Window
    {
        private readonly System.Windows.Controls.WebBrowser _browser;
        private readonly TextBox _urlBox;

        public BrowserViewWindow(string initialUrl = null)
        {
            Title = "浏览器"; Width = 1000; Height = 700;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);

            var panel = new DockPanel { Margin = new Thickness(4) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var btnBack = new Button { Content = "←", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnForward = new Button { Content = "→", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnRefresh = new Button { Content = "⟳", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            _urlBox = new TextBox { FontSize = 12, Padding = new Thickness(4) }; IdeTheme.Bind(_urlBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_urlBox);
            var btnGo = new Button { Content = "Go", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(4, 0, 0, 0) };
            toolbar.Children.Add(btnBack); toolbar.Children.Add(btnForward); toolbar.Children.Add(btnRefresh); toolbar.Children.Add(_urlBox); toolbar.Children.Add(btnGo);
            DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);

            _browser = new System.Windows.Controls.WebBrowser();
            panel.Children.Add(_browser);
            Content = panel;

            btnBack.Click += (s, e) => { try { _browser.GoBack(); } catch { } };
            btnForward.Click += (s, e) => { try { _browser.GoForward(); } catch { } };
            btnRefresh.Click += (s, e) => { try { _browser.Refresh(); } catch { } };
            btnGo.Click += (s, e) => Navigate(_urlBox.Text);
            _urlBox.KeyDown += (s, e) => { if (e.Key == Key.Enter) Navigate(_urlBox.Text); };

            if (!string.IsNullOrEmpty(initialUrl)) { _urlBox.Text = initialUrl; Navigate(initialUrl); }
        }

        private void Navigate(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            if (!url.StartsWith("http")) url = "https://" + url;
            try { _browser.Navigate(url); } catch { }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  212. Workspace Service 工作区服务 — 参考: workbench/contrib/workspace/
    // ════════════════════════════════════════════════════════════════

    public sealed class WorkspaceInfo
    {
        public string RootPath { get; set; }
        public string Name { get; set; }
        public List<string> Folders { get; set; } = new List<string>();
        public DateTime OpenedAt { get; set; } = DateTime.Now;
    }

    public sealed class WorkspaceService
    {
        private static readonly Lazy<WorkspaceService> _instance = new Lazy<WorkspaceService>(() => new WorkspaceService());
        public static WorkspaceService Instance => _instance.Value;
        public WorkspaceInfo Current { get; private set; }
        private readonly List<WorkspaceInfo> _recent = new List<WorkspaceInfo>();
        public Action OnWorkspaceChanged { get; set; }
        private WorkspaceService() { }

        public void OpenWorkspace(string path)
        {
            Current = new WorkspaceInfo { RootPath = path, Name = Path.GetFileName(path), Folders = new List<string> { path } };
            _recent.RemoveAll(w => w.RootPath == path); _recent.Insert(0, Current);
            if (_recent.Count > 10) _recent.RemoveAt(_recent.Count - 1);
            OnWorkspaceChanged?.Invoke();
            TelemetryService.Instance.TrackEvent("workspace.open");
        }

        public void CloseWorkspace() { Current = null; OnWorkspaceChanged?.Invoke(); }
        public List<WorkspaceInfo> GetRecent() => _recent.ToList();
        public void AddFolder(string path) { if (Current != null && !Current.Folders.Contains(path)) { Current.Folders.Add(path); OnWorkspaceChanged?.Invoke(); } }
        public void RemoveFolder(string path) { if (Current != null) { Current.Folders.Remove(path); OnWorkspaceChanged?.Invoke(); } }
    }

    // ════════════════════════════════════════════════════════════════
    //  213. Workspaces Service 多工作区 — 参考: workbench/contrib/workspaces/
    // ════════════════════════════════════════════════════════════════

    public sealed class WorkspacesService
    {
        private static readonly Lazy<WorkspacesService> _instance = new Lazy<WorkspacesService>(() => new WorkspacesService());
        public static WorkspacesService Instance => _instance.Value;
        private readonly List<WorkspaceInfo> _savedWorkspaces = new List<WorkspaceInfo>();
        private WorkspacesService() { }

        public void SaveWorkspace(WorkspaceInfo ws) { _savedWorkspaces.RemoveAll(w => w.RootPath == ws.RootPath); _savedWorkspaces.Add(ws); }
        public List<WorkspaceInfo> GetSavedWorkspaces() => _savedWorkspaces.ToList();
        public void DeleteWorkspace(string path) { _savedWorkspaces.RemoveAll(w => w.RootPath == path); }
        public WorkspaceInfo GetWorkspace(string path) => _savedWorkspaces.FirstOrDefault(w => w.RootPath == path);
    }

    // ════════════════════════════════════════════════════════════════
    //  214. Webview View Webview 视图 — 参考: workbench/contrib/webviewView/
    // ════════════════════════════════════════════════════════════════

    public sealed class WebviewView : UserControl
    {
        private readonly System.Windows.Controls.WebBrowser _browser;

        public WebviewView()
        {
            _browser = new System.Windows.Controls.WebBrowser();
            _browser.NavigateToString("<html><body style=\"margin:0;padding:8px;font-family:sans-serif;font-size:12px;\"><p>Webview View</p></body></html>");
            Content = _browser;
        }

        public void SetContent(string html) { _browser.NavigateToString(html ?? "<html><body></body></html>"); }
        public void SetTitle(string title) { /* 可以更新标题栏 */ }
    }

    // ════════════════════════════════════════════════════════════════
    //  215. Webview Panel Service Webview 面板服务 — 参考: workbench/contrib/webviewPanel/
    // ════════════════════════════════════════════════════════════════

    public sealed class WebviewPanelService
    {
        private static readonly Lazy<WebviewPanelService> _instance = new Lazy<WebviewPanelService>(() => new WebviewPanelService());
        public static WebviewPanelService Instance => _instance.Value;
        private readonly List<WebviewPanelWindow> _panels = new List<WebviewPanelWindow>();
        private WebviewPanelService() { }

        public WebviewPanelWindow Create(string title, string htmlContent)
        {
            var panel = new WebviewPanelWindow(title, htmlContent);
            _panels.Add(panel);
            panel.Closed += (s, e) => _panels.Remove(panel);
            return panel;
        }

        public List<WebviewPanelWindow> GetPanels() => _panels.ToList();
        public void CloseAll() { foreach (var p in _panels) try { p.Close(); } catch { } _panels.Clear(); }
    }
}