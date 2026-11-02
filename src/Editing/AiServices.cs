using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  416. AI Completion Engine — AI 补全引擎
    //     参考: extensions/copilot/src/completions
    // ════════════════════════════════════════════════════════════════

    public sealed class AiCompletionRequest { public string Prompt { get; set; } public string Context { get; set; } public string Language { get; set; } public int MaxTokens { get; set; } = 128; public double Temperature { get; set; } = 0.2; public string Model { get; set; } = "gpt-4o-mini"; public string ApiKey { get; set; } public string ApiBase { get; set; } = "https://api.openai.com/v1"; }
    public sealed class AiCompletionResponse { public string Text { get; set; } public bool IsError { get; set; } public string Error { get; set; } public int TokensUsed { get; set; } public string Model { get; set; } public double ProcessingTime { get; set; } }

    public sealed class AiCompletionEngine
    {
        private static readonly Lazy<AiCompletionEngine> _instance = new Lazy<AiCompletionEngine>(() => new AiCompletionEngine());
        public static AiCompletionEngine Instance => _instance.Value;
        public string ApiKey { get; set; }
        public string ApiBase { get; set; } = "https://api.openai.com/v1";
        public string Model { get; set; } = "gpt-4o-mini";
        public bool IsEnabled { get; set; } = true;
        public Action<string> OnLog { get; set; }
        private AiCompletionEngine() { }

        public async Task<AiCompletionResponse> GetCompletionAsync(AiCompletionRequest request, CancellationToken token = default)
        {
            if (!IsEnabled || string.IsNullOrEmpty(request.ApiKey ?? ApiKey))
                return new AiCompletionResponse { IsError = true, Error = "AI 补全未启用或 API Key 未设置" };
            try
            {
                var sw = Stopwatch.StartNew();
                var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                httpClient.DefaultRequestHeaders.Add("Authorization", "Bearer " + (request.ApiKey ?? ApiKey));
                var body = new { model = request.Model ?? Model, messages = new[] { new { role = "system", content = BuildSystemPrompt(request.Language) }, new { role = "user", content = BuildUserPrompt(request) } }, max_tokens = request.MaxTokens, temperature = request.Temperature, stream = false };
                var json = JsonSerializer.Serialize(body);
                var content = new StringContent(json, Encoding.UTF8, "application/json");
                var baseUrl = request.ApiBase ?? ApiBase; if (!baseUrl.EndsWith("/")) baseUrl += "/";
                var response = await httpClient.PostAsync(baseUrl + "chat/completions", content, token);
                var responseJson = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode) return new AiCompletionResponse { IsError = true, Error = "API 返回错误: " + response.StatusCode };
                using (var doc = JsonDocument.Parse(responseJson))
                { var text = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString(); var usage = doc.RootElement.GetProperty("usage"); sw.Stop(); return new AiCompletionResponse { Text = text, TokensUsed = usage.GetProperty("total_tokens").GetInt32(), Model = request.Model ?? Model, ProcessingTime = sw.ElapsedMilliseconds / 1000.0 }; }
            }
            catch (OperationCanceledException) { return new AiCompletionResponse { IsError = true, Error = "请求已取消" }; }
            catch (Exception ex) { OnLog?.Invoke("AI 补全失败: " + ex.Message); return new AiCompletionResponse { IsError = true, Error = ex.Message }; }
        }

        private string BuildSystemPrompt(string language) { return string.Format("你是一个专业的{0}编程助手。只返回代码，不要解释。", string.IsNullOrEmpty(language) ? "编程" : language); }
        private string BuildUserPrompt(AiCompletionRequest request) { var sb = new StringBuilder(); if (!string.IsNullOrEmpty(request.Context)) { sb.AppendLine("上下文代码:"); sb.AppendLine(request.Context); sb.AppendLine(); } sb.AppendLine("请补全以下代码:"); sb.AppendLine(request.Prompt); return sb.ToString(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  417. AI Code Review — AI 代码审查
    // ════════════════════════════════════════════════════════════════

    public sealed class AiCodeReviewItem { public string Category { get; set; } public string Severity { get; set; } public string Message { get; set; } public int Line { get; set; } public string Suggestion { get; set; } }

    public sealed class AiCodeReviewer
    {
        private readonly AiCompletionEngine _engine;
        public AiCodeReviewer() { _engine = AiCompletionEngine.Instance; }

        public async Task<List<AiCodeReviewItem>> ReviewAsync(string code, string language = "csharp", CancellationToken token = default)
        {
            var items = new List<AiCodeReviewItem>();
            try { var request = new AiCompletionRequest { Prompt = "审查以下代码，找出bug和安全问题。JSON返回: [{\"category\":\"bug\",\"severity\":\"error\",\"message\":\"\",\"line\":0,\"suggestion\":\"\"}]\n\n" + code, Language = language, MaxTokens = 1024, Temperature = 0.1 }; var response = await _engine.GetCompletionAsync(request, token); if (response.IsError || string.IsNullOrEmpty(response.Text)) return items; var text = CleanJson(response.Text); using (var doc = JsonDocument.Parse(text)) { foreach (var item in doc.RootElement.EnumerateArray()) { items.Add(new AiCodeReviewItem { Category = item.TryGetProperty("category", out var c) ? c.GetString() : "", Severity = item.TryGetProperty("severity", out var s) ? s.GetString() : "info", Message = item.TryGetProperty("message", out var m) ? m.GetString() : "", Line = item.TryGetProperty("line", out var l) ? l.GetInt32() : 0, Suggestion = item.TryGetProperty("suggestion", out var sg) ? sg.GetString() : "" }); } } }
            catch { }
            return items;
        }

        public async Task<AiCodeReviewItem> ReviewLineAsync(string code, int line, string language = "csharp", CancellationToken token = default) { var items = await ReviewAsync(code, language, token); return items.FirstOrDefault(i => i.Line == line) ?? items.FirstOrDefault(); }
        private static string CleanJson(string text) { var t = text.Trim(); if (t.StartsWith("```")) t = t.Substring(t.IndexOf('\n') + 1); if (t.Contains("```")) t = t.Substring(0, t.IndexOf("```")); return t.Trim(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  418. AI Refactoring Advisor — AI 重构建议
    // ════════════════════════════════════════════════════════════════

    public sealed class AiRefactoringSuggestion { public string Type { get; set; } public string Description { get; set; } public string RefactoredCode { get; set; } public string Explanation { get; set; } public List<string> Benefits { get; set; } = new List<string>(); }

    public sealed class AiRefactoringAdvisor
    {
        private readonly AiCompletionEngine _engine;
        public AiRefactoringAdvisor() { _engine = AiCompletionEngine.Instance; }

        public async Task<AiRefactoringSuggestion> SuggestRefactoringAsync(string code, string refactoringType = "general", string language = "csharp", CancellationToken token = default)
        {
            try { var request = new AiCompletionRequest { Prompt = "重构以下代码，类型: " + refactoringType + "\n返回JSON: {\"type\":\"\",\"description\":\"\",\"refactoredCode\":\"\",\"explanation\":\"\",\"benefits\":[]}\n\n" + code, Language = language, MaxTokens = 2048, Temperature = 0.2 }; var response = await _engine.GetCompletionAsync(request, token); if (response.IsError) return new AiRefactoringSuggestion { Type = refactoringType, Description = "失败: " + response.Error }; var text = response.Text.Trim(); if (text.StartsWith("```")) text = text.Substring(text.IndexOf('\n') + 1); if (text.Contains("```")) text = text.Substring(0, text.IndexOf("```")); using (var doc = JsonDocument.Parse(text.Trim())) { var r = new AiRefactoringSuggestion { Type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : refactoringType, Description = doc.RootElement.TryGetProperty("description", out var d) ? d.GetString() : "", RefactoredCode = doc.RootElement.TryGetProperty("refactoredCode", out var rc) ? rc.GetString() : "", Explanation = doc.RootElement.TryGetProperty("explanation", out var e) ? e.GetString() : "" }; if (doc.RootElement.TryGetProperty("benefits", out var b) && b.ValueKind == JsonValueKind.Array) foreach (var item in b.EnumerateArray()) r.Benefits.Add(item.GetString()); return r; } }
            catch (Exception ex) { return new AiRefactoringSuggestion { Type = refactoringType, Description = "异常: " + ex.Message }; }
        }

        public List<string> GetAvailableRefactorings() => new List<string> { "提取方法", "内联变量", "简化条件", "消除重复", "提取接口", "封装字段", "重命名", "改变签名", "合并条件", "拆分方法" };
    }

    // ════════════════════════════════════════════════════════════════
    //  419. AI Documentation Generator — AI 文档生成
    // ════════════════════════════════════════════════════════════════

    public sealed class AiDocGenerator
    {
        private readonly AiCompletionEngine _engine;
        public AiDocGenerator() { _engine = AiCompletionEngine.Instance; }

        public async Task<string> GenerateDocCommentAsync(string code, string language = "csharp", CancellationToken token = default) { try { var request = new AiCompletionRequest { Prompt = "为以下代码生成XML文档注释。只返回注释+代码:\n\n" + code, Language = language, MaxTokens = 512, Temperature = 0.1 }; var response = await _engine.GetCompletionAsync(request, token); return response.IsError ? "" : response.Text?.Trim() ?? ""; } catch { return ""; } }
        public async Task<string> GenerateReadmeAsync(string projectDescription, List<string> features, CancellationToken token = default) { try { var sb = new StringBuilder(); sb.AppendLine("生成 README.md:"); sb.AppendLine("项目: " + projectDescription); sb.AppendLine("功能:"); foreach (var f in features) sb.AppendLine("- " + f); var request = new AiCompletionRequest { Prompt = sb.ToString(), Language = "markdown", MaxTokens = 2048, Temperature = 0.3 }; var response = await _engine.GetCompletionAsync(request, token); return response.IsError ? "" : response.Text ?? ""; } catch { return ""; } }
        public async Task<string> GenerateApiDocAsync(string code, string language = "csharp", CancellationToken token = default) { try { var request = new AiCompletionRequest { Prompt = "生成API文档（参数/返回值/示例）:\n\n" + code, Language = language, MaxTokens = 1024, Temperature = 0.2 }; var response = await _engine.GetCompletionAsync(request, token); return response.IsError ? "" : response.Text ?? ""; } catch { return ""; } }
    }

    // ════════════════════════════════════════════════════════════════
    //  420. AI Error Explainer — AI 错误解释器
    // ════════════════════════════════════════════════════════════════

    public sealed class AiErrorExplanation { public string Title { get; set; } public string RootCause { get; set; } public string Solution { get; set; } public List<string> Steps { get; set; } = new List<string>(); public List<string> References { get; set; } = new List<string>(); }

    public sealed class AiErrorExplainer
    {
        private readonly AiCompletionEngine _engine;
        public AiErrorExplainer() { _engine = AiCompletionEngine.Instance; }

        public async Task<AiErrorExplanation> ExplainErrorAsync(string errorMessage, string code = null, string language = "csharp", CancellationToken token = default)
        {
            try { var sb = new StringBuilder(); sb.AppendLine("解释错误并给出修复:"); sb.AppendLine("错误: " + errorMessage); if (!string.IsNullOrEmpty(code)) { sb.AppendLine("代码:"); sb.AppendLine(code); } sb.AppendLine("JSON: {\"title\":\"\",\"rootCause\":\"\",\"solution\":\"\",\"steps\":[],\"references\":[]}"); var request = new AiCompletionRequest { Prompt = sb.ToString(), Language = language, MaxTokens = 1024, Temperature = 0.1 }; var response = await _engine.GetCompletionAsync(request, token); if (response.IsError) return new AiErrorExplanation { Title = errorMessage, RootCause = "失败: " + response.Error }; var text = response.Text.Trim(); if (text.StartsWith("```")) text = text.Substring(text.IndexOf('\n') + 1); if (text.Contains("```")) text = text.Substring(0, text.IndexOf("```")); using (var doc = JsonDocument.Parse(text.Trim())) { var r = new AiErrorExplanation { Title = doc.RootElement.TryGetProperty("title", out var t) ? t.GetString() : errorMessage, RootCause = doc.RootElement.TryGetProperty("rootCause", out var rc) ? rc.GetString() : "", Solution = doc.RootElement.TryGetProperty("solution", out var s) ? s.GetString() : "" }; if (doc.RootElement.TryGetProperty("steps", out var steps) && steps.ValueKind == JsonValueKind.Array) foreach (var st in steps.EnumerateArray()) r.Steps.Add(st.GetString()); if (doc.RootElement.TryGetProperty("references", out var refs) && refs.ValueKind == JsonValueKind.Array) foreach (var rf in refs.EnumerateArray()) r.References.Add(rf.GetString()); return r; } }
            catch (Exception ex) { return new AiErrorExplanation { Title = errorMessage, RootCause = "异常: " + ex.Message }; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  421. AI Test Generator — AI 测试生成
    // ════════════════════════════════════════════════════════════════

    public sealed class AiTestResult { public string TestCode { get; set; } public string TestFramework { get; set; } public List<string> TestCases { get; set; } = new List<string>(); }

    public sealed class AiTestGenerator
    {
        private readonly AiCompletionEngine _engine;
        public AiTestGenerator() { _engine = AiCompletionEngine.Instance; }

        public async Task<AiTestResult> GenerateTestsAsync(string code, string framework = "xunit", string language = "csharp", CancellationToken token = default)
        {
            try { var request = new AiCompletionRequest { Prompt = "用" + framework + "生成单元测试。只返回代码:\n\n" + code, Language = language, MaxTokens = 2048, Temperature = 0.2 }; var response = await _engine.GetCompletionAsync(request, token); if (response.IsError) return new AiTestResult { TestFramework = framework }; var result = new AiTestResult { TestCode = response.Text, TestFramework = framework }; foreach (Match m in Regex.Matches(response.Text ?? "", @"(?:Fact|Test|public void)\s+(\w+)\s*\(")) result.TestCases.Add(m.Groups[1].Value); return result; }
            catch { return new AiTestResult { TestFramework = framework }; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  422. AI Chat Context Manager — AI 对话上下文管理
    // ════════════════════════════════════════════════════════════════

    public sealed class AiChatMessage { public string Role { get; set; } public string Content { get; set; } public DateTime Timestamp { get; set; } = DateTime.Now; public Dictionary<string, object> Metadata { get; set; } = new Dictionary<string, object>(); }
    public sealed class AiChatContext { public List<AiChatMessage> Messages { get; set; } = new List<AiChatMessage>(); public string ActiveFile { get; set; } public string ActiveLanguage { get; set; } public string Selection { get; set; } public int MaxMessages { get; set; } = 50; public int TokenCount { get; set; } }

    public sealed class AiChatContextManager
    {
        private static readonly Lazy<AiChatContextManager> _instance = new Lazy<AiChatContextManager>(() => new AiChatContextManager());
        public static AiChatContextManager Instance => _instance.Value;
        private readonly AiChatContext _context = new AiChatContext();
        public Action<AiChatMessage> OnMessageAdded { get; set; }
        private AiChatContextManager() { }

        public void AddMessage(string role, string content, Dictionary<string, object> metadata = null) { _context.Messages.Add(new AiChatMessage { Role = role, Content = content, Metadata = metadata ?? new Dictionary<string, object>() }); if (_context.Messages.Count > _context.MaxMessages) _context.Messages.RemoveAt(0); UpdateTokenCount(); OnMessageAdded?.Invoke(_context.Messages.Last()); }
        public void Clear() { _context.Messages.Clear(); _context.TokenCount = 0; }
        public AiChatContext GetContext() => _context;
        public void SetActiveFile(string file, string language) { _context.ActiveFile = file; _context.ActiveLanguage = language; }
        public void SetSelection(string selection) { _context.Selection = selection; }
        public string BuildContextPrompt() { var sb = new StringBuilder(); if (!string.IsNullOrEmpty(_context.ActiveFile)) sb.AppendLine("当前文件: " + _context.ActiveFile); if (!string.IsNullOrEmpty(_context.ActiveLanguage)) sb.AppendLine("语言: " + _context.ActiveLanguage); if (!string.IsNullOrEmpty(_context.Selection)) { sb.AppendLine("选中的代码:"); sb.AppendLine(_context.Selection); } return sb.ToString(); }
        public List<AiChatMessage> GetMessages() => _context.Messages.ToList();
        private void UpdateTokenCount() { _context.TokenCount = _context.Messages.Sum(m => m.Content?.Length / 4 ?? 0); }
    }

    // ════════════════════════════════════════════════════════════════
    //  423. AI Chat Session Persistence — AI 会话持久化
    // ════════════════════════════════════════════════════════════════

    public sealed class AiSessionStore
    {
        private static readonly Lazy<AiSessionStore> _instance = new Lazy<AiSessionStore>(() => new AiSessionStore());
        public static AiSessionStore Instance => _instance.Value;
        private readonly string _storeDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FreePressIDE", "ai_sessions");
        private AiSessionStore() { Directory.CreateDirectory(_storeDir); }

        public void SaveSession(string sessionName, List<AiChatMessage> messages) { try { var path = Path.Combine(_storeDir, sessionName + ".json"); var data = messages.Select(m => new { role = m.Role, content = m.Content, timestamp = m.Timestamp.ToString("O") }); var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }); File.WriteAllText(path, json); } catch (Exception ex) { NotificationService.Instance.Info("保存失败: " + ex.Message); } }
        public List<AiChatMessage> LoadSession(string sessionName) { try { var path = Path.Combine(_storeDir, sessionName + ".json"); if (!File.Exists(path)) return new List<AiChatMessage>(); var json = File.ReadAllText(path); var messages = new List<AiChatMessage>(); using (var doc = JsonDocument.Parse(json)) { foreach (var item in doc.RootElement.EnumerateArray()) messages.Add(new AiChatMessage { Role = item.GetProperty("role").GetString(), Content = item.GetProperty("content").GetString(), Timestamp = DateTime.Parse(item.GetProperty("timestamp").GetString()) }); } return messages; } catch { return new List<AiChatMessage>(); } }
        public List<string> ListSessions() { try { return Directory.GetFiles(_storeDir, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)).ToList(); } catch { return new List<string>(); } }
        public void DeleteSession(string sessionName) { try { var path = Path.Combine(_storeDir, sessionName + ".json"); if (File.Exists(path)) File.Delete(path); } catch { } }
    }

    // ════════════════════════════════════════════════════════════════
    //  424. Copilot-Style Inline Completion — Copilot 式内联补全
    // ════════════════════════════════════════════════════════════════

    public sealed class InlineCompletionItem { public string InsertText { get; set; } public int Line { get; set; } public int Column { get; set; } public string Prefix { get; set; } public double Confidence { get; set; } }

    public sealed class CopilotInlineCompletion
    {
        private static readonly Lazy<CopilotInlineCompletion> _instance = new Lazy<CopilotInlineCompletion>(() => new CopilotInlineCompletion());
        public static CopilotInlineCompletion Instance => _instance.Value;
        private readonly AiCompletionEngine _engine;
        private InlineCompletionItem _pendingCompletion;
        private CancellationTokenSource _cts;
        public Action<InlineCompletionItem> OnCompletionReady { get; set; }
        public int DebounceMs { get; set; } = 300;
        public bool IsEnabled { get; set; } = true;
        private CopilotInlineCompletion() { _engine = AiCompletionEngine.Instance; }

        public async void RequestCompletion(string filePath, string source, int line, int column)
        {
            if (!IsEnabled || !_engine.IsEnabled) return;
            _cts?.Cancel(); _cts = new CancellationTokenSource(); var token = _cts.Token;
            try { await Task.Delay(DebounceMs, token); if (token.IsCancellationRequested) return; var lines = source.Split('\n'); var context = new StringBuilder(); int startLine = Math.Max(0, line - 20); for (int i = startLine; i < line; i++) context.AppendLine(lines[i]); context.AppendLine(lines[line - 1].Substring(0, Math.Min(column - 1, lines[line - 1].Length))); var request = new AiCompletionRequest { Prompt = "补全光标后的代码（只返回补全部分）:\n\n" + context.ToString(), Language = "csharp", MaxTokens = 64, Temperature = 0.1 }; var response = await _engine.GetCompletionAsync(request, token); if (response.IsError || string.IsNullOrEmpty(response.Text)) { _pendingCompletion = null; return; } _pendingCompletion = new InlineCompletionItem { InsertText = response.Text.Trim(), Line = line, Column = column, Confidence = 0.8 }; OnCompletionReady?.Invoke(_pendingCompletion); }
            catch (OperationCanceledException) { }
            catch { }
        }

        public InlineCompletionItem GetPendingCompletion() => _pendingCompletion;
        public void AcceptCompletion() { _pendingCompletion = null; }
        public void DismissCompletion() { _pendingCompletion = null; _cts?.Cancel(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  425. Semantic Code Search — 语义代码搜索
    // ════════════════════════════════════════════════════════════════

    public sealed class SemanticSearchResult { public string FilePath { get; set; } public int Line { get; set; } public string Snippet { get; set; } public double Score { get; set; } public string MatchType { get; set; } }

    public sealed class SemanticCodeSearch
    {
        private static readonly Lazy<SemanticCodeSearch> _instance = new Lazy<SemanticCodeSearch>(() => new SemanticCodeSearch());
        public static SemanticCodeSearch Instance => _instance.Value;
        private SemanticCodeSearch() { }

        public List<SemanticSearchResult> Search(string query, List<string> filePaths, int maxResults = 20)
        {
            var results = new List<SemanticSearchResult>(); var queryLower = query.ToLowerInvariant();
            foreach (var file in filePaths) { try { var lines = File.ReadAllLines(file); for (int i = 0; i < lines.Length; i++) { var line = lines[i].Trim(); if (string.IsNullOrEmpty(line)) continue; double score = 0; if (line.Contains(query)) score = 1.0; else if (line.ToLowerInvariant().Contains(queryLower)) score = 0.9; else if (queryLower.Split(' ').All(w => line.ToLowerInvariant().Contains(w))) score = 0.7; if (score > 0) results.Add(new SemanticSearchResult { FilePath = file, Line = i + 1, Snippet = line, Score = score, MatchType = "text" }); } } catch { } }
            return results.OrderByDescending(r => r.Score).Take(maxResults).ToList();
        }

        public async Task<List<SemanticSearchResult>> SemanticSearchAsync(string query, List<string> filePaths, CancellationToken token = default)
        {
            try { var results = Search(query, filePaths, 50); var request = new AiCompletionRequest { Prompt = "语义搜索排序:\n查询: " + query + "\n结果:\n" + string.Join("\n", results.Select(r => r.FilePath + ":" + r.Line)) + "\n返回前10行号:", MaxTokens = 200, Temperature = 0.0 }; var response = await AiCompletionEngine.Instance.GetCompletionAsync(request, token); if (!response.IsError) { var nums = Regex.Matches(response.Text ?? "", @"\d+").Select(m => int.Parse(m.Value)).Where(n => n > 0 && n <= results.Count).Take(10); return nums.Select(n => results[n - 1]).ToList(); } }
            catch { }
            return Search(query, filePaths, 20);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  426. MCP Protocol Enhancer — MCP 协议增强
    // ════════════════════════════════════════════════════════════════

    public sealed class McpToolDefinition { public string Name { get; set; } public string Description { get; set; } public string InputSchema { get; set; } public Func<JsonElement, object> Handler { get; set; } public bool IsEnabled { get; set; } = true; }

    public sealed class McpProtocolEnhancer
    {
        private static readonly Lazy<McpProtocolEnhancer> _instance = new Lazy<McpProtocolEnhancer>(() => new McpProtocolEnhancer());
        public static McpProtocolEnhancer Instance => _instance.Value;
        private readonly List<McpToolDefinition> _tools = new List<McpToolDefinition>();
        private McpProtocolEnhancer() { RegisterBuiltins(); }

        private void RegisterBuiltins()
        {
            _tools.Add(new McpToolDefinition { Name = "read_file", Description = "读取文件", InputSchema = "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"}}}", Handler = (args) => { string path = args.GetProperty("path").GetString(); return File.ReadAllText(path); } });
            _tools.Add(new McpToolDefinition { Name = "write_file", Description = "写入文件", InputSchema = "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"content\":{\"type\":\"string\"}}}", Handler = (args) => { string path = args.GetProperty("path").GetString(); string content = args.GetProperty("content").GetString(); File.WriteAllText(path, content); return "OK"; } });
            _tools.Add(new McpToolDefinition { Name = "list_files", Description = "列出文件", InputSchema = "{\"type\":\"object\",\"properties\":{\"dir\":{\"type\":\"string\"}}}", Handler = (args) => { string dir = args.GetProperty("dir").GetString(); return Directory.GetFiles(dir, "*", SearchOption.AllDirectories); } });
            _tools.Add(new McpToolDefinition { Name = "search_code", Description = "搜索代码", InputSchema = "{\"type\":\"object\",\"properties\":{\"query\":{\"type\":\"string\"},\"dir\":{\"type\":\"string\"}}}", Handler = (args) => { string query = args.GetProperty("query").GetString(); string dir = args.TryGetProperty("dir", out var d) ? d.GetString() : "."; var results = SemanticCodeSearch.Instance.Search(query, Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories).Where(f => IsCodeFile(f)).ToList(), 20); return results; } });
        }

        private static bool IsCodeFile(string path) { var ext = Path.GetExtension(path).ToLowerInvariant(); return new[] { ".cs", ".cpp", ".h", ".lsp", ".dcl", ".fdcl", ".py", ".js", ".ts" }.Contains(ext); }
        public List<McpToolDefinition> GetTools() => _tools.Where(t => t.IsEnabled).ToList();
        public void RegisterTool(McpToolDefinition tool) { if (!_tools.Any(t => t.Name == tool.Name)) _tools.Add(tool); }
        public void UnregisterTool(string name) { var t = _tools.FirstOrDefault(x => x.Name == name); if (t != null) t.IsEnabled = false; }
        public object ExecuteTool(string name, JsonElement args) { var tool = _tools.FirstOrDefault(t => t.Name == name && t.IsEnabled); return tool?.Handler?.Invoke(args) ?? (object)("Tool not found: " + name); }
        public string SerializeToolsList() { return JsonSerializer.Serialize(_tools.Select(t => new { name = t.Name, description = t.Description, inputSchema = t.InputSchema }), new JsonSerializerOptions { WriteIndented = true }); }
    }

    // ════════════════════════════════════════════════════════════════
    //  427. AI Tool Chain Integration — AI 工具链集成
    // ════════════════════════════════════════════════════════════════

    public sealed class AiToolChain
    {
        private static readonly Lazy<AiToolChain> _instance = new Lazy<AiToolChain>(() => new AiToolChain());
        public static AiToolChain Instance => _instance.Value;
        public Action<string> OnLog { get; set; }
        private AiToolChain() { }

        public async Task<string> ExecuteWithToolsAsync(string userMessage, CancellationToken token = default)
        {
            var tools = McpProtocolEnhancer.Instance.GetTools();
            var toolPrompt = string.Format("用户请求: {0}\n可用工具: {1}\n如需调用工具返回JSON: {{\"tool\":\"name\",\"args\":{{}}}}", userMessage, string.Join(", ", tools.Select(t => t.Name)));
            var request = new AiCompletionRequest { Prompt = toolPrompt, MaxTokens = 256, Temperature = 0.0 };
            var response = await AiCompletionEngine.Instance.GetCompletionAsync(request, token);
            if (response.IsError) return response.Error;
            var text = response.Text?.Trim() ?? "";
            try { if (text.StartsWith("{") && text.Contains("\"tool\"")) { using (var doc = JsonDocument.Parse(text)) { var toolName = doc.RootElement.GetProperty("tool").GetString(); var args = doc.RootElement.GetProperty("args"); var result = McpProtocolEnhancer.Instance.ExecuteTool(toolName, args); OnLog?.Invoke("工具调用: " + toolName + " -> " + result); var followUp = await AiCompletionEngine.Instance.GetCompletionAsync(new AiCompletionRequest { Prompt = "工具结果:\n" + result.ToString() + "\n\n请基于以上结果回答用户: " + userMessage, MaxTokens = 512, Temperature = 0.3 }, token); return followUp.IsError ? result.ToString() : followUp.Text; } } }
            catch { }
            return text;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  428. AI Code Explanation — AI 代码解释
    // ════════════════════════════════════════════════════════════════

    public sealed class AiCodeExplainer
    {
        private readonly AiCompletionEngine _engine;
        public AiCodeExplainer() { _engine = AiCompletionEngine.Instance; }

        public async Task<string> ExplainAsync(string code, string language = "csharp", string detailLevel = "summary", CancellationToken token = default)
        {
            try { var request = new AiCompletionRequest { Prompt = "解释以下代码（" + detailLevel + "）:\n\n" + code, Language = language, MaxTokens = 1024, Temperature = 0.2 }; var response = await _engine.GetCompletionAsync(request, token); return response.IsError ? "" : response.Text ?? ""; }
            catch { return ""; }
        }

        public async Task<string> ExplainLineByLineAsync(string code, string language = "csharp", CancellationToken token = default)
        {
            try { var request = new AiCompletionRequest { Prompt = "逐行解释以下代码:\n\n" + code, Language = language, MaxTokens = 2048, Temperature = 0.2 }; var response = await _engine.GetCompletionAsync(request, token); return response.IsError ? "" : response.Text ?? ""; }
            catch { return ""; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  429. AI Commit Message Generator — AI 提交消息生成
    // ════════════════════════════════════════════════════════════════

    public sealed class AiCommitGenerator
    {
        private readonly AiCompletionEngine _engine;
        public AiCommitGenerator() { _engine = AiCompletionEngine.Instance; }

        public async Task<string> GenerateCommitMessageAsync(string diff, CancellationToken token = default)
        {
            try { var request = new AiCompletionRequest { Prompt = "根据以下 git diff 生成简洁的提交消息（中文，不超过50字）:\n\n" + diff, MaxTokens = 100, Temperature = 0.3 }; var response = await _engine.GetCompletionAsync(request, token); return response.IsError ? "" : response.Text?.Trim() ?? ""; }
            catch { return ""; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  430. AI Code Translator — AI 代码翻译器
    // ════════════════════════════════════════════════════════════════

    public sealed class AiCodeTranslator
    {
        private readonly AiCompletionEngine _engine;
        public AiCodeTranslator() { _engine = AiCompletionEngine.Instance; }

        public async Task<string> TranslateAsync(string code, string fromLang, string toLang, CancellationToken token = default)
        {
            try { var request = new AiCompletionRequest { Prompt = "将以下" + fromLang + "代码翻译为" + toLang + "。只返回代码:\n\n" + code, MaxTokens = 2048, Temperature = 0.1 }; var response = await _engine.GetCompletionAsync(request, token); return response.IsError ? "" : response.Text ?? ""; }
            catch { return ""; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  431. AI Regex Generator — AI 正则表达式生成器
    // ════════════════════════════════════════════════════════════════

    public sealed class AiRegexGenerator
    {
        private readonly AiCompletionEngine _engine;
        public AiRegexGenerator() { _engine = AiCompletionEngine.Instance; }

        public async Task<(string pattern, string explanation)> GenerateRegexAsync(string description, CancellationToken token = default)
        {
            try { var request = new AiCompletionRequest { Prompt = "生成一个正则表达式匹配: " + description + "\n返回JSON: {\"pattern\":\"\",\"explanation\":\"\"}", MaxTokens = 256, Temperature = 0.1 }; var response = await _engine.GetCompletionAsync(request, token); if (response.IsError) return ("", ""); var text = response.Text.Trim(); if (text.StartsWith("```")) text = text.Substring(text.IndexOf('\n') + 1); if (text.Contains("```")) text = text.Substring(0, text.IndexOf("```")); using (var doc = JsonDocument.Parse(text.Trim())) { return (doc.RootElement.TryGetProperty("pattern", out var p) ? p.GetString() : "", doc.RootElement.TryGetProperty("explanation", out var e) ? e.GetString() : ""); } }
            catch { return ("", ""); }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  432. AI Performance Analyzer — AI 性能分析器
    // ════════════════════════════════════════════════════════════════

    public sealed class AiPerfIssue { public string Category { get; set; } public string Description { get; set; } public int Line { get; set; } public string Suggestion { get; set; } public string Severity { get; set; } public string Impact { get; set; } }

    public sealed class AiPerformanceAnalyzer
    {
        private readonly AiCompletionEngine _engine;
        public AiPerformanceAnalyzer() { _engine = AiCompletionEngine.Instance; }

        public async Task<List<AiPerfIssue>> AnalyzeAsync(string code, string language = "csharp", CancellationToken token = default)
        {
            var issues = new List<AiPerfIssue>();
            try { var request = new AiCompletionRequest { Prompt = "分析以下代码的性能问题。JSON返回: [{\"category\":\"\",\"description\":\"\",\"line\":0,\"suggestion\":\"\",\"severity\":\"\",\"impact\":\"\"}]\n\n" + code, Language = language, MaxTokens = 1024, Temperature = 0.1 }; var response = await _engine.GetCompletionAsync(request, token); if (response.IsError || string.IsNullOrEmpty(response.Text)) return issues; var text = response.Text.Trim(); if (text.StartsWith("```")) text = text.Substring(text.IndexOf('\n') + 1); if (text.Contains("```")) text = text.Substring(0, text.IndexOf("```")); using (var doc = JsonDocument.Parse(text.Trim())) { foreach (var item in doc.RootElement.EnumerateArray()) { issues.Add(new AiPerfIssue { Category = item.TryGetProperty("category", out var c) ? c.GetString() : "", Description = item.TryGetProperty("description", out var d) ? d.GetString() : "", Line = item.TryGetProperty("line", out var l) ? l.GetInt32() : 0, Suggestion = item.TryGetProperty("suggestion", out var s) ? s.GetString() : "", Severity = item.TryGetProperty("severity", out var sv) ? sv.GetString() : "info", Impact = item.TryGetProperty("impact", out var i) ? i.GetString() : "" }); } } }
            catch { }
            return issues;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  433. AI Security Scanner — AI 安全扫描器
    // ════════════════════════════════════════════════════════════════

    public sealed class AiSecurityIssue { public string Type { get; set; } public string Severity { get; set; } public string Description { get; set; } public int Line { get; set; } public string Remediation { get; set; } public string CweId { get; set; } }

    public sealed class AiSecurityScanner
    {
        private readonly AiCompletionEngine _engine;
        public AiSecurityScanner() { _engine = AiCompletionEngine.Instance; }

        public async Task<List<AiSecurityIssue>> ScanAsync(string code, string language = "csharp", CancellationToken token = default)
        {
            var issues = new List<AiSecurityIssue>();
            try { var request = new AiCompletionRequest { Prompt = "扫描以下代码的安全漏洞。JSON返回: [{\"type\":\"\",\"severity\":\"\",\"description\":\"\",\"line\":0,\"remediation\":\"\",\"cweId\":\"\"}]\n\n" + code, Language = language, MaxTokens = 1024, Temperature = 0.1 }; var response = await _engine.GetCompletionAsync(request, token); if (response.IsError || string.IsNullOrEmpty(response.Text)) return issues; var text = response.Text.Trim(); if (text.StartsWith("```")) text = text.Substring(text.IndexOf('\n') + 1); if (text.Contains("```")) text = text.Substring(0, text.IndexOf("```")); using (var doc = JsonDocument.Parse(text.Trim())) { foreach (var item in doc.RootElement.EnumerateArray()) { issues.Add(new AiSecurityIssue { Type = item.TryGetProperty("type", out var t) ? t.GetString() : "", Severity = item.TryGetProperty("severity", out var s) ? s.GetString() : "info", Description = item.TryGetProperty("description", out var d) ? d.GetString() : "", Line = item.TryGetProperty("line", out var l) ? l.GetInt32() : 0, Remediation = item.TryGetProperty("remediation", out var r) ? r.GetString() : "", CweId = item.TryGetProperty("cweId", out var c) ? c.GetString() : "" }); } } }
            catch { }
            return issues;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  434. AI Variable Namer — AI 变量命名建议器
    // ════════════════════════════════════════════════════════════════

    public sealed class AiVariableNamer
    {
        private readonly AiCompletionEngine _engine;
        public AiVariableNamer() { _engine = AiCompletionEngine.Instance; }

        public async Task<List<string>> SuggestNamesAsync(string context, string type, string language = "csharp", CancellationToken token = default)
        {
            try { var request = new AiCompletionRequest { Prompt = "为以下上下文中的" + type + "类型变量建议5个好名字（每行一个）:\n" + context, Language = language, MaxTokens = 100, Temperature = 0.5 }; var response = await _engine.GetCompletionAsync(request, token); if (response.IsError) return new List<string>(); return (response.Text ?? "").Split('\n').Select(s => s.Trim().TrimStart('-').Trim()).Where(s => !string.IsNullOrEmpty(s)).Take(5).ToList(); }
            catch { return new List<string>(); }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  435. AI Complexity Analyzer — AI 复杂度分析器
    // ════════════════════════════════════════════════════════════════

    public sealed class AiComplexityReport { public int CyclomaticComplexity { get; set; } public int CognitiveComplexity { get; set; } public int NestingDepth { get; set; } public int LineCount { get; set; } public string Rating { get; set; } public List<string> Suggestions { get; set; } = new List<string>(); }

    public sealed class AiComplexityAnalyzer
    {
        private readonly AiCompletionEngine _engine;
        public AiComplexityAnalyzer() { _engine = AiCompletionEngine.Instance; }

        public async Task<AiComplexityReport> AnalyzeAsync(string code, CancellationToken token = default)
        {
            try { var request = new AiCompletionRequest { Prompt = "分析以下代码的复杂度。JSON: {\"cyclomaticComplexity\":0,\"cognitiveComplexity\":0,\"nestingDepth\":0,\"lineCount\":0,\"rating\":\"\",\"suggestions\":[]}\n\n" + code, MaxTokens = 512, Temperature = 0.1 }; var response = await _engine.GetCompletionAsync(request, token); if (response.IsError) return new AiComplexityReport(); var text = response.Text.Trim(); if (text.StartsWith("```")) text = text.Substring(text.IndexOf('\n') + 1); if (text.Contains("```")) text = text.Substring(0, text.IndexOf("```")); using (var doc = JsonDocument.Parse(text.Trim())) { var r = new AiComplexityReport { CyclomaticComplexity = doc.RootElement.TryGetProperty("cyclomaticComplexity", out var c) && c.TryGetInt32(out int cv) ? cv : 0, CognitiveComplexity = doc.RootElement.TryGetProperty("cognitiveComplexity", out var cog) && cog.TryGetInt32(out int cogv) ? cogv : 0, NestingDepth = doc.RootElement.TryGetProperty("nestingDepth", out var n) && n.TryGetInt32(out int nv) ? nv : 0, LineCount = doc.RootElement.TryGetProperty("lineCount", out var l) && l.TryGetInt32(out int lv) ? lv : 0, Rating = doc.RootElement.TryGetProperty("rating", out var rt) ? rt.GetString() : "C" }; if (doc.RootElement.TryGetProperty("suggestions", out var sug) && sug.ValueKind == JsonValueKind.Array) foreach (var s in sug.EnumerateArray()) r.Suggestions.Add(s.GetString()); return r; } }
            catch { return new AiComplexityReport(); }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  436. AI Dependency Analyzer — AI 依赖分析器
    // ════════════════════════════════════════════════════════════════

    public sealed class AiDependencyInfo { public List<string> Dependencies { get; set; } = new List<string>(); public List<string> CircularDependencies { get; set; } = new List<string>(); public List<string> UnusedDependencies { get; set; } = new List<string>(); public List<string> OutdatedDependencies { get; set; } = new List<string>(); }

    public sealed class AiDependencyAnalyzer
    {
        private readonly AiCompletionEngine _engine;
        public AiDependencyAnalyzer() { _engine = AiCompletionEngine.Instance; }

        public async Task<AiDependencyInfo> AnalyzeAsync(string code, string language = "csharp", CancellationToken token = default)
        {
            try { var request = new AiCompletionRequest { Prompt = "分析以下代码的依赖关系。JSON: {\"dependencies\":[],\"circularDependencies\":[],\"unusedDependencies\":[],\"outdatedDependencies\":[]}\n\n" + code, Language = language, MaxTokens = 512, Temperature = 0.1 }; var response = await _engine.GetCompletionAsync(request, token); if (response.IsError) return new AiDependencyInfo(); var text = response.Text.Trim(); if (text.StartsWith("```")) text = text.Substring(text.IndexOf('\n') + 1); if (text.Contains("```")) text = text.Substring(0, text.IndexOf("```")); using (var doc = JsonDocument.Parse(text.Trim())) { var r = new AiDependencyInfo(); if (doc.RootElement.TryGetProperty("dependencies", out var deps) && deps.ValueKind == JsonValueKind.Array) foreach (var d in deps.EnumerateArray()) r.Dependencies.Add(d.GetString()); if (doc.RootElement.TryGetProperty("circularDependencies", out var circ) && circ.ValueKind == JsonValueKind.Array) foreach (var c in circ.EnumerateArray()) r.CircularDependencies.Add(c.GetString()); if (doc.RootElement.TryGetProperty("unusedDependencies", out var unused) && unused.ValueKind == JsonValueKind.Array) foreach (var u in unused.EnumerateArray()) r.UnusedDependencies.Add(u.GetString()); return r; } }
            catch { return new AiDependencyInfo(); }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  437. AI Code Summarizer — AI 代码摘要器
    // ════════════════════════════════════════════════════════════════

    public sealed class AiCodeSummary { public string Summary { get; set; } public string Purpose { get; set; } public List<string> KeyClasses { get; set; } = new List<string>(); public List<string> KeyMethods { get; set; } = new List<string>(); public List<string> Dependencies { get; set; } = new List<string>(); }

    public sealed class AiCodeSummarizer
    {
        private readonly AiCompletionEngine _engine;
        public AiCodeSummarizer() { _engine = AiCompletionEngine.Instance; }

        public async Task<AiCodeSummary> SummarizeAsync(string code, CancellationToken token = default)
        {
            try { var request = new AiCompletionRequest { Prompt = "总结以下代码。JSON: {\"summary\":\"\",\"purpose\":\"\",\"keyClasses\":[],\"keyMethods\":[],\"dependencies\":[]}\n\n" + code, MaxTokens = 512, Temperature = 0.2 }; var response = await _engine.GetCompletionAsync(request, token); if (response.IsError) return new AiCodeSummary(); var text = response.Text.Trim(); if (text.StartsWith("```")) text = text.Substring(text.IndexOf('\n') + 1); if (text.Contains("```")) text = text.Substring(0, text.IndexOf("```")); using (var doc = JsonDocument.Parse(text.Trim())) { var r = new AiCodeSummary { Summary = doc.RootElement.TryGetProperty("summary", out var s) ? s.GetString() : "", Purpose = doc.RootElement.TryGetProperty("purpose", out var p) ? p.GetString() : "" }; if (doc.RootElement.TryGetProperty("keyClasses", out var kc) && kc.ValueKind == JsonValueKind.Array) foreach (var c in kc.EnumerateArray()) r.KeyClasses.Add(c.GetString()); if (doc.RootElement.TryGetProperty("keyMethods", out var km) && km.ValueKind == JsonValueKind.Array) foreach (var m in km.EnumerateArray()) r.KeyMethods.Add(m.GetString()); return r; } }
            catch { return new AiCodeSummary(); }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  438. AI Natural Language to Code — AI 自然语言转代码
    // ════════════════════════════════════════════════════════════════

    public sealed class AiNaturalLanguageCoder
    {
        private readonly AiCompletionEngine _engine;
        public AiNaturalLanguageCoder() { _engine = AiCompletionEngine.Instance; }

        public async Task<string> GenerateCodeAsync(string description, string language = "csharp", CancellationToken token = default)
        {
            try { var request = new AiCompletionRequest { Prompt = "根据以下描述生成" + language + "代码。只返回代码:\n\n" + description, Language = language, MaxTokens = 2048, Temperature = 0.2 }; var response = await _engine.GetCompletionAsync(request, token); return response.IsError ? "" : response.Text ?? ""; }
            catch { return ""; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  439. AI Chat Panel — AI 聊天面板（WPF UI）
    // ════════════════════════════════════════════════════════════════

    public sealed class AiChatPanel : Window
    {
        private readonly TextBox _inputBox;
        private readonly RichTextBox _outputBox;
        private readonly Button _sendBtn;
        private readonly ComboBox _modelCombo;

        public AiChatPanel()
        {
            Title = "AI 助手";
            Width = 700; Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            IdeTheme.Apply(this);
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _outputBox = new RichTextBox { IsReadOnly = true, Margin = new Thickness(4), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _outputBox.Document.Blocks.Add(new Paragraph(new Run("AI 助手已就绪。请输入问题...")));
            Grid.SetRow(_outputBox, 0); grid.Children.Add(_outputBox);

            _inputBox = new TextBox { Margin = new Thickness(4), Height = 80, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(_inputBox, 1); grid.Children.Add(_inputBox);

            var bottomPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
            _modelCombo = new ComboBox { Width = 150, Margin = new Thickness(0, 0, 8, 0) };
            _modelCombo.Items.Add("gpt-4o-mini"); _modelCombo.Items.Add("gpt-4o"); _modelCombo.Items.Add("gpt-3.5-turbo"); _modelCombo.SelectedIndex = 0;
            bottomPanel.Children.Add(_modelCombo);
            _sendBtn = new Button { Content = "发送", Padding = new Thickness(16, 4, 16, 4) };
            _sendBtn.Click += async (s, e) => await SendAsync();
            bottomPanel.Children.Add(_sendBtn);
            Grid.SetRow(bottomPanel, 2); grid.Children.Add(bottomPanel);
            Content = grid;
            _inputBox.KeyDown += async (s, e) => { if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control) await SendAsync(); };
        }

        private async Task SendAsync()
        {
            var input = _inputBox.Text.Trim();
            if (string.IsNullOrEmpty(input)) return;
            _inputBox.Clear(); _sendBtn.IsEnabled = false;
            _outputBox.Document.Blocks.Add(new Paragraph(new Run("用户: " + input) { FontWeight = FontWeights.Bold }));
            var ctx = AiChatContextManager.Instance;
            ctx.AddMessage("user", input);
            var request = new AiCompletionRequest { Prompt = ctx.BuildContextPrompt() + "\n\n用户问题: " + input, Model = (string)_modelCombo.SelectedItem, MaxTokens = 1024, Temperature = 0.3 };
            var response = await AiCompletionEngine.Instance.GetCompletionAsync(request);
            var answer = response.IsError ? ("错误: " + response.Error) : (response.Text ?? "");
            ctx.AddMessage("assistant", answer);
            _outputBox.Document.Blocks.Add(new Paragraph(new Run("AI: " + answer)));
            _sendBtn.IsEnabled = true;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  440. AI Batch Processor — AI 批量处理器
    //     批量执行 AI 操作（审查/重构/文档化多个文件）
    // ════════════════════════════════════════════════════════════════

    public sealed class AiBatchProcessor
    {
        private static readonly Lazy<AiBatchProcessor> _instance = new Lazy<AiBatchProcessor>(() => new AiBatchProcessor());
        public static AiBatchProcessor Instance => _instance.Value;
        public Action<string, int, int> OnProgress { get; set; } // (fileName, current, total)
        private AiBatchProcessor() { }

        public async Task<Dictionary<string, List<AiCodeReviewItem>>> BatchReviewAsync(List<string> filePaths, CancellationToken token = default)
        {
            var results = new Dictionary<string, List<AiCodeReviewItem>>();
            var reviewer = new AiCodeReviewer();
            int total = filePaths.Count;
            for (int i = 0; i < filePaths.Count; i++)
            {
                if (token.IsCancellationRequested) break;
                var file = filePaths[i];
                OnProgress?.Invoke(Path.GetFileName(file), i + 1, total);
                try { var code = File.ReadAllText(file); var items = await reviewer.ReviewAsync(code, DetectLanguage(file), token); results[file] = items; }
                catch { results[file] = new List<AiCodeReviewItem>(); }
            }
            return results;
        }

        public async Task<Dictionary<string, string>> BatchDocumentAsync(List<string> filePaths, CancellationToken token = default)
        {
            var results = new Dictionary<string, string>();
            var docGen = new AiDocGenerator();
            int total = filePaths.Count;
            for (int i = 0; i < filePaths.Count; i++)
            {
                if (token.IsCancellationRequested) break;
                var file = filePaths[i];
                OnProgress?.Invoke(Path.GetFileName(file), i + 1, total);
                try { var code = File.ReadAllText(file); var doc = await docGen.GenerateDocCommentAsync(code, DetectLanguage(file), token); results[file] = doc; }
                catch { results[file] = ""; }
            }
            return results;
        }

        private static string DetectLanguage(string filePath) { var ext = Path.GetExtension(filePath).ToLowerInvariant(); switch (ext) { case ".cs": return "csharp"; case ".cpp": case ".h": return "cpp"; case ".lsp": return "autolisp"; case ".py": return "python"; default: return "text"; } }
    }
}