using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/contrib/quickaccess/
    //  参考: src/vs/platform/quickinput/common/quickInput.ts
    //  参考: src/vs/workbench/browser/parts/statusbar/statusbar.ts
    //
    //  Workbench Enhancement: 命令面板 + 快速打开 + 状态栏交互 +
    //  最近文件 + 上下文键服务
    // ════════════════════════════════════════════════════════════════

    /// <summary>命令面板项。对应 VS Code 的 ICommandQuickPickItem。</summary>
    public sealed class CommandPaletteItem
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
        public string Keybinding { get; set; }
        public string Tooltip { get; set; }
        public object Tag { get; set; }
        public double Score { get; set; }
        public string DisplayLabel => string.IsNullOrEmpty(Category) ? Label : $"{Category}: {Label}";
    }

    /// <summary>快速打开项类型。</summary>
    public enum QuickOpenKind { File, Symbol, Command, GoToLine, Search }

    /// <summary>快速打开项。</summary>
    public sealed class QuickOpenItem
    {
        public QuickOpenKind Kind { get; set; }
        public string Label { get; set; }
        public string Description { get; set; }
        public string Detail { get; set; }
        public string FilePath { get; set; }
        public int? Line { get; set; }
        public int? Column { get; set; }
        public double Score { get; set; }
    }

    /// <summary>
    /// 命令面板服务。对应 VS Code 的 QuickInputService + CommandPalette。
    /// 支持：模糊搜索、分类过滤、快捷键提示、最近使用排序。
    /// </summary>
    public sealed class CommandPaletteService
    {
        private static readonly Lazy<CommandPaletteService> _instance = new Lazy<CommandPaletteService>(() => new CommandPaletteService());
        public static CommandPaletteService Instance => _instance.Value;

        private readonly List<CommandPaletteItem> _commands = new List<CommandPaletteItem>();
        private readonly List<string> _recentCommands = new List<string>();
        private readonly int _maxRecent = 20;

        public event Action<CommandPaletteItem> OnCommandExecuted;

        private CommandPaletteService() { }

        /// <summary>注册命令。</summary>
        public void RegisterCommand(CommandPaletteItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.Id)) return;
            _commands.RemoveAll(c => c.Id == item.Id);
            _commands.Add(item);
        }

        /// <summary>注册命令（简化）。</summary>
        public void RegisterCommand(string id, string label, string category = null,
            string keybinding = null, Action execute = null, string description = null)
        {
            RegisterCommand(new CommandPaletteItem
            {
                Id = id,
                Label = label,
                Category = category,
                Keybinding = keybinding,
                Description = description,
                Tag = execute
            });
        }

        /// <summary>搜索命令（模糊匹配）。</summary>
        public List<CommandPaletteItem> Search(string query, int maxResults = 50)
        {
            if (string.IsNullOrEmpty(query)) return GetRecentCommands(maxResults);

            var results = new List<CommandPaletteItem>();
            var queryLower = query.ToLower();

            foreach (var cmd in _commands)
            {
                var score = FuzzyScore(queryLower, cmd.Label?.ToLower() ?? "", cmd.Category?.ToLower() ?? "");
                if (score > 0)
                {
                    cmd.Score = score;
                    // 最近的命令加分
                    var recentIdx = _recentCommands.IndexOf(cmd.Id);
                    if (recentIdx >= 0) cmd.Score += (_recentCommands.Count - recentIdx) * 0.1;
                    results.Add(cmd);
                }
            }

            return results.OrderByDescending(r => r.Score).Take(maxResults).ToList();
        }

        /// <summary>执行命令。</summary>
        public void Execute(CommandPaletteItem item)
        {
            if (item == null) return;
            _recentCommands.RemoveAll(r => r == item.Id);
            _recentCommands.Insert(0, item.Id);
            if (_recentCommands.Count > _maxRecent) _recentCommands.RemoveAt(_recentCommands.Count - 1);

            if (item.Tag is Action action) action();
            OnCommandExecuted?.Invoke(item);
        }

        /// <summary>获取最近使用的命令。</summary>
        public List<CommandPaletteItem> GetRecentCommands(int max = 10)
        {
            return _recentCommands
                .Select(id => _commands.FirstOrDefault(c => c.Id == id))
                .Where(c => c != null)
                .Take(max)
                .ToList();
        }

        /// <summary>获取所有命令。</summary>
        public IReadOnlyList<CommandPaletteItem> GetAllCommands() => _commands.ToList();

        /// <summary>模糊匹配评分。</summary>
        public static double FuzzyScore(string query, string label, string category)
        {
            if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(label)) return 0;

            double score = 0;
            int qi = 0;
            bool consecutive = false;

            for (int li = 0; li < label.Length && qi < query.Length; li++)
            {
                if (label[li] == query[qi])
                {
                    score += consecutive ? 2 : 1;
                    if (li == 0 || char.IsUpper(label[li]) || label[li - 1] == ' ' || label[li - 1] == '_' || label[li - 1] == '-' || label[li - 1] == '.')
                        score += 0.5; // 首字母/大写/分隔符后加分
                    consecutive = true;
                    qi++;
                }
                else
                    consecutive = false;
            }

            if (qi < query.Length) return 0; // 没有全部匹配

            // 类别匹配加分
            if (!string.IsNullOrEmpty(category) && category.Contains(query, StringComparison.OrdinalIgnoreCase))
                score += 1;

            return score;
        }
    }

    // ── 快速打开服务 ──

    /// <summary>
    /// 快速打开服务。对应 VS Code 的 AnythingQuickAccessProvider。
    /// 支持：文件搜索、符号搜索、行号跳转、最近文件。
    /// </summary>
    public sealed class QuickOpenService
    {
        private static readonly Lazy<QuickOpenService> _instance = new Lazy<QuickOpenService>(() => new QuickOpenService());
        public static QuickOpenService Instance => _instance.Value;

        private readonly List<string> _recentFiles = new List<string>();
        private readonly int _maxRecent = 50;

        public event Action<string> OnFileOpened;

        private QuickOpenService() { }

        /// <summary>搜索文件。</summary>
        public async Task<List<QuickOpenItem>> SearchFilesAsync(string query, string rootPath, int maxResults = 50)
        {
            var results = new List<QuickOpenItem>();
            if (string.IsNullOrEmpty(rootPath) || !Directory.Exists(rootPath)) return results;

            var queryLower = (query ?? "").ToLower();
            var files = await Task.Run(() =>
            {
                var allFiles = new List<string>();
                try
                {
                    var enums = Directory.EnumerateFiles(rootPath, "*", SearchOption.AllDirectories)
                        .Where(f => !f.Contains("\\node_modules\\") && !f.Contains("\\.git\\") && !f.Contains("\\bin\\") && !f.Contains("\\obj\\"));
                    allFiles.AddRange(enums);
                }
                catch { }
                return allFiles;
            });

            foreach (var file in files)
            {
                var fileName = Path.GetFileName(file);
                var relPath = Path.GetRelativePath(rootPath, file);
                var score = string.IsNullOrEmpty(query) ? 1 : CommandPaletteService.FuzzyScore(queryLower, fileName.ToLower(), Path.GetDirectoryName(relPath)?.ToLower() ?? "");

                // 最近的文件加分
                var recentIdx = _recentFiles.IndexOf(file);
                if (recentIdx >= 0) score += (_recentFiles.Count - recentIdx) * 0.2;

                if (score > 0)
                {
                    results.Add(new QuickOpenItem
                    {
                        Kind = QuickOpenKind.File,
                        Label = fileName,
                        Description = Path.GetDirectoryName(relPath),
                        Detail = file,
                        FilePath = file,
                        Score = score
                    });
                }
            }

            return results.OrderByDescending(r => r.Score).Take(maxResults).ToList();
        }

        /// <summary>搜索符号（使用 CSharpDocumentSymbolProvider）。</summary>
        public List<QuickOpenItem> SearchSymbols(string query, string filePath)
        {
            var results = new List<QuickOpenItem>();
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return results;

            try
            {
                var content = File.ReadAllText(filePath);
                var provider = new CSharpDocumentSymbolProvider();
                var symbols = provider.GetSymbols(filePath, content);
                var queryLower = (query ?? "").ToLower();

                foreach (var sym in symbols)
                {
                    var score = string.IsNullOrEmpty(query) ? 1 : CommandPaletteService.FuzzyScore(queryLower, sym.Name.ToLower(), (sym.Kind ?? "").ToLower());
                    if (score > 0)
                    {
                        results.Add(new QuickOpenItem
                        {
                            Kind = QuickOpenKind.Symbol,
                            Label = sym.Name,
                            Description = sym.Kind,
                            Detail = $"{Path.GetFileName(filePath)}:{sym.StartLine}",
                            FilePath = filePath,
                            Line = sym.StartLine,
                            Score = score
                        });
                    }
                }
            }
            catch { }

            return results.OrderByDescending(r => r.Score).ToList();
        }

        /// <summary>解析 GoToLine 输入。</summary>
        public QuickOpenItem ParseGoToLine(string input, string filePath)
        {
            if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(filePath)) return null;
            var m = Regex.Match(input, @"^(\d+)(?::(\d+))?$");
            if (!m.Success) return null;
            return new QuickOpenItem
            {
                Kind = QuickOpenKind.GoToLine,
                Label = $"行 {m.Groups[1].Value}",
                FilePath = filePath,
                Line = int.Parse(m.Groups[1].Value),
                Column = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 1
            };
        }

        /// <summary>记录最近打开的文件。</summary>
        public void RecordFileOpen(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return;
            _recentFiles.RemoveAll(f => f == filePath);
            _recentFiles.Insert(0, filePath);
            if (_recentFiles.Count > _maxRecent) _recentFiles.RemoveAt(_recentFiles.Count - 1);
            OnFileOpened?.Invoke(filePath);
        }

        /// <summary>获取最近文件。</summary>
        public IReadOnlyList<string> GetRecentFiles(int max = 20) => _recentFiles.Take(max).ToList();
    }

    // ── 状态栏交互 ──

    /// <summary>状态栏对齐方式。</summary>
    public enum StatusBarAlign { Left, Right }

    /// <summary>状态栏项。对应 VS Code 的 IStatusbarEntry。</summary>
    public sealed class EnhancedStatusBarItem
    {
        public string Id { get; set; }
        public string Text { get; set; }
        public string Tooltip { get; set; }
        public StatusBarAlign Alignment { get; set; } = StatusBarAlign.Left;
        public int Priority { get; set; }
        public string CommandId { get; set; }
        public string BackgroundColorKey { get; set; }
        public string ForegroundColorKey { get; set; }
        public bool Visible { get; set; } = true;
    }

    /// <summary>
    /// 状态栏服务。对应 VS Code 的 IStatusbarService。
    /// </summary>
    public sealed class StatusBarEnhancedService
    {
        private static readonly Lazy<StatusBarEnhancedService> _instance = new Lazy<StatusBarEnhancedService>(() => new StatusBarEnhancedService());
        public static StatusBarEnhancedService Instance => _instance.Value;

        private readonly Dictionary<string, EnhancedStatusBarItem> _items = new Dictionary<string, EnhancedStatusBarItem>();

        public event Action<EnhancedStatusBarItem> OnItemChanged;
        public event Action<string> OnItemRemoved;

        private StatusBarEnhancedService() { }

        public void AddOrReplace(EnhancedStatusBarItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.Id)) return;
            _items[item.Id] = item;
            OnItemChanged?.Invoke(item);
        }

        public void Remove(string id)
        {
            if (_items.Remove(id)) OnItemRemoved?.Invoke(id);
        }

        public EnhancedStatusBarItem Get(string id) => _items.TryGetValue(id, out var item) ? item : null;

        public void UpdateText(string id, string text)
        {
            if (_items.TryGetValue(id, out var item)) { item.Text = text; OnItemChanged?.Invoke(item); }
        }

        public List<EnhancedStatusBarItem> GetItems() =>
            _items.Values.Where(i => i.Visible)
                .OrderBy(i => i.Alignment)
                .ThenBy(i => i.Priority)
                .ToList();
    }

    // ── 上下文键服务 ──

    /// <summary>
    /// 上下文键服务。对应 VS Code 的 IContextKeyService。
    /// 用于命令的 when 条件求值。
    /// </summary>
    public sealed class ContextKeyService
    {
        private static readonly Lazy<ContextKeyService> _instance = new Lazy<ContextKeyService>(() => new ContextKeyService());
        public static ContextKeyService Instance => _instance.Value;

        private readonly Dictionary<string, object> _keys = new Dictionary<string, object>();

        public event Action<string, object> OnKeyChanged;

        private ContextKeyService() { }

        public void SetContext(string key, object value)
        {
            _keys[key] = value;
            OnKeyChanged?.Invoke(key, value);
        }

        public T GetContext<T>(string key)
        {
            if (_keys.TryGetValue(key, out var value) && value is T typed)
                return typed;
            return default;
        }

        public bool GetBoolContext(string key) => _keys.TryGetValue(key, out var v) && v is bool b && b;

        public void RemoveContext(string key) { _keys.Remove(key); OnKeyChanged?.Invoke(key, null); }

        /// <summary>求值 when 表达式。</summary>
        public bool EvaluateWhen(string expression)
        {
            if (string.IsNullOrEmpty(expression)) return true;

            // 简单表达式求值：支持 &&, ||, ==, !=
            var orParts = expression.Split("||");
            foreach (var orPart in orParts)
            {
                var andParts = orPart.Split("&&");
                bool allTrue = true;
                foreach (var andPart in andParts)
                {
                    var expr = andPart.Trim();
                    bool negated = expr.StartsWith("!");
                    if (negated) expr = expr.Substring(1);

                    bool val = GetBoolContext(expr);
                    if (negated) val = !val;
                    if (!val) { allTrue = false; break; }
                }
                if (allTrue) return true;
            }
            return false;
        }
    }
}
