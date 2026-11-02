using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  83. Editor Options 续 — 参考: src/vs/editor/common/config/editorOptions/
    // ════════════════════════════════════════════════════════════════

    public sealed class EditorOptionsManager
    {
        private static readonly Lazy<EditorOptionsManager> _instance = new Lazy<EditorOptionsManager>(() => new EditorOptionsManager());
        public static EditorOptionsManager Instance => _instance.Value;

        private readonly EditorOptions _options = new EditorOptions();
        public EditorOptions Options => _options;
        public Action<EditorOptions> OnOptionsChanged { get; set; }

        private EditorOptionsManager() { }

        public void ApplyToEditor(TextEditor editor)
        {
            if (editor == null) return;
            editor.FontSize = _options.FontSize;
            editor.FontFamily = new FontFamily(_options.FontFamily);
            editor.WordWrap = _options.WordWrap;
            editor.ShowLineNumbers = true;
            editor.Options.ConvertTabsToSpaces = _options.InsertSpaces == "true";
            editor.Options.IndentationSize = _options.TabSize;
        }

        public void SetOption(string key, object value)
        {
            switch (key)
            {
                case "editor.fontSize": _options.FontSize = Convert.ToInt32(value); break;
                case "editor.fontFamily": _options.FontFamily = value?.ToString(); break;
                case "editor.tabSize": _options.TabSize = Convert.ToInt32(value); break;
                case "editor.wordWrap": _options.WordWrap = Convert.ToBoolean(value); break;
                case "editor.minimap.enabled": _options.MinimapEnabled = Convert.ToBoolean(value); break;
                case "editor.renderIndentGuides": _options.RenderIndentGuides = Convert.ToBoolean(value); break;
            }
            OnOptionsChanged?.Invoke(_options);
        }

        public object GetOption(string key)
        {
            switch (key)
            {
                case "editor.fontSize": return _options.FontSize;
                case "editor.fontFamily": return _options.FontFamily;
                case "editor.tabSize": return _options.TabSize;
                case "editor.wordWrap": return _options.WordWrap;
                case "editor.minimap.enabled": return _options.MinimapEnabled;
                case "editor.renderIndentGuides": return _options.RenderIndentGuides;
                default: return null;
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  84. Language Service 语言服务 — 参考: src/vs/editor/common/languages/
    //  VS Code: language registration, detection, configuration.
    // ════════════════════════════════════════════════════════════════

    public sealed class LanguageDescriptor
    {
        public string Id { get; set; }
        public string[] Extensions { get; set; }
        public string[] Aliases { get; set; }
        public string ConfigurationFile { get; set; }
        public string FirstLineRegex { get; set; }
    }

    /// <summary>
    /// 语言服务。对应 VS Code 的 LanguageService。
    /// 管理语言注册、文件扩展名映射。
    /// </summary>
    public sealed class LanguageService
    {
        private static readonly Lazy<LanguageService> _instance = new Lazy<LanguageService>(() => new LanguageService());
        public static LanguageService Instance => _instance.Value;

        private readonly List<LanguageDescriptor> _languages = new List<LanguageDescriptor>();

        private LanguageService()
        {
            // 内置语言
            _languages.Add(new LanguageDescriptor { Id = "lisp", Extensions = new[] { ".lisp", ".lsp", ".cl", ".el" }, Aliases = new[] { "Lisp", "Common Lisp" } });
            _languages.Add(new LanguageDescriptor { Id = "csharp", Extensions = new[] { ".cs" }, Aliases = new[] { "C#", "CSharp" } });
            _languages.Add(new LanguageDescriptor { Id = "javascript", Extensions = new[] { ".js", ".mjs", ".cjs" }, Aliases = new[] { "JavaScript", "javascript" } });
            _languages.Add(new LanguageDescriptor { Id = "typescript", Extensions = new[] { ".ts", ".tsx" }, Aliases = new[] { "TypeScript", "ts" } });
            _languages.Add(new LanguageDescriptor { Id = "python", Extensions = new[] { ".py", ".pyw" }, Aliases = new[] { "Python", "py" } });
            _languages.Add(new LanguageDescriptor { Id = "json", Extensions = new[] { ".json" }, Aliases = new[] { "JSON", "json" } });
            _languages.Add(new LanguageDescriptor { Id = "xml", Extensions = new[] { ".xml", ".xaml", ".csproj", ".props", ".targets" }, Aliases = new[] { "XML", "xml" } });
            _languages.Add(new LanguageDescriptor { Id = "html", Extensions = new[] { ".html", ".htm" }, Aliases = new[] { "HTML", "html" } });
            _languages.Add(new LanguageDescriptor { Id = "css", Extensions = new[] { ".css", ".scss", ".less" }, Aliases = new[] { "CSS", "css" } });
            _languages.Add(new LanguageDescriptor { Id = "markdown", Extensions = new[] { ".md", ".markdown" }, Aliases = new[] { "Markdown", "md" } });
            _languages.Add(new LanguageDescriptor { Id = "go", Extensions = new[] { ".go" }, Aliases = new[] { "Go", "go" } });
            _languages.Add(new LanguageDescriptor { Id = "rust", Extensions = new[] { ".rs" }, Aliases = new[] { "Rust", "rust" } });
            _languages.Add(new LanguageDescriptor { Id = "java", Extensions = new[] { ".java" }, Aliases = new[] { "Java", "java" } });
            _languages.Add(new LanguageDescriptor { Id = "sql", Extensions = new[] { ".sql" }, Aliases = new[] { "SQL", "sql" } });
            _languages.Add(new LanguageDescriptor { Id = "yaml", Extensions = new[] { ".yaml", ".yml" }, Aliases = new[] { "YAML", "yaml" } });
            _languages.Add(new LanguageDescriptor { Id = "shell", Extensions = new[] { ".sh", ".bash", ".zsh" }, Aliases = new[] { "Shell", "bash" } });
            _languages.Add(new LanguageDescriptor { Id = "plaintext", Extensions = new[] { ".txt", ".log" }, Aliases = new[] { "Plain Text", "text" } });
        }

        public void Register(LanguageDescriptor lang)
        {
            if (!_languages.Any(l => l.Id == lang.Id)) _languages.Add(lang);
        }

        public string DetectLanguage(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return "plaintext";
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            var lang = _languages.FirstOrDefault(l => l.Extensions != null && l.Extensions.Contains(ext));
            return lang?.Id ?? "plaintext";
        }

        public List<LanguageDescriptor> GetLanguages() => _languages.ToList();
        public LanguageDescriptor GetLanguage(string id) => _languages.FirstOrDefault(l => l.Id == id);
    }

    // ════════════════════════════════════════════════════════════════
    //  85. Workspace Symbol 工作区符号搜索 — 参考: src/vs/workbench/contrib/search/
    //  VS Code: Ctrl+T 全工作区符号搜索。
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 工作区符号搜索。对应 VS Code 的 WorkspaceSymbolProvider。
    /// 搜索整个工作区中的符号（函数、类、变量）。
    /// </summary>
    public sealed class WorkspaceSymbolSearch
    {
        private readonly string _workspaceRoot;

        public WorkspaceSymbolSearch(string workspaceRoot)
        {
            _workspaceRoot = workspaceRoot ?? ".";
        }

        public List<SymbolSearchResult> Search(string query, int maxResults = 50)
        {
            var results = new List<SymbolSearchResult>();
            if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(_workspaceRoot)) return results;

            try
            {
                string[] extensions = { ".cs", ".js", ".ts", ".py", ".lisp", ".lsp", ".cl", ".el", ".go", ".rs", ".java" };
                var files = Directory.GetFiles(_workspaceRoot, "*.*", SearchOption.AllDirectories)
                    .Where(f => extensions.Contains(Path.GetExtension(f).ToLowerInvariant())
                        && !f.Contains(Path.DirectorySeparatorChar + "node_modules" + Path.DirectorySeparatorChar)
                        && !f.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar))
                    .Take(200);

                foreach (var file in files)
                {
                    try
                    {
                        var text = File.ReadAllText(file);
                        var lines = text.Split('\n');
                        for (int i = 0; i < lines.Length && results.Count < maxResults; i++)
                        {
                            string line = lines[i];
                            // 匹配函数/类/变量定义
                            var regex = new Regex(@"\b(defun|defvar|defmacro|class|struct|interface|enum|function|func|def|public|private|protected)\s+([A-Za-z_][A-Za-z0-9_]*)");
                            var m = regex.Match(line);
                            if (m.Success)
                            {
                                string name = m.Groups[2].Value;
                                if (name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    results.Add(new SymbolSearchResult
                                    {
                                        Name = name,
                                        File = file,
                                        Line = i + 1,
                                        Kind = m.Groups[1].Value,
                                        Preview = line.Trim()
                                    });
                                }
                            }
                            // 也匹配查询词的直接出现
                            else if (line.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 && line.Length < 200)
                            {
                                // 搜索变量定义
                                var varRegex = new Regex(@"\b(var|let|const|int|string|bool|double)\s+([A-Za-z_][A-Za-z0-9_]*)");
                                var vm = varRegex.Match(line);
                                if (vm.Success)
                                {
                                    results.Add(new SymbolSearchResult
                                    {
                                        Name = vm.Groups[2].Value,
                                        File = file,
                                        Line = i + 1,
                                        Kind = vm.Groups[1].Value,
                                        Preview = line.Trim()
                                    });
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }

            return results;
        }
    }

    public sealed class SymbolSearchResult
    {
        public string Name { get; set; }
        public string File { get; set; }
        public int Line { get; set; }
        public string Kind { get; set; }
        public string Preview { get; set; }
        public string FileDisplay => Path.GetFileName(File) + ":" + Line;
    }

    /// <summary>
    /// 工作区符号搜索窗口。对应 VS Code 的 WorkspaceSymbolQuickPick。
    /// </summary>
    public sealed class WorkspaceSymbolWindow : Window
    {
        private readonly WorkspaceSymbolSearch _search;
        private readonly TextBox _input;
        private readonly ListBox _list;
        private List<SymbolSearchResult> _results = new List<SymbolSearchResult>();
        private DispatcherTimer _debounce;

        public Action<string, int> OnNavigate { get; set; }

        public WorkspaceSymbolWindow(string workspaceRoot)
        {
            _search = new WorkspaceSymbolSearch(workspaceRoot);
            Title = "搜索符号 (Ctrl+T)";
            Width = 600; Height = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            var panel = new DockPanel { Margin = new Thickness(8) };
            _input = new TextBox { FontSize = 13, Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.Bind(_input, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);
            var hint = new TextBlock { Text = "输入符号名称搜索工作区...", FontSize = 10, Opacity = 0.6, Margin = new Thickness(2, 0, 0, 4) };
            var inputPanel = new StackPanel();
            inputPanel.Children.Add(hint);
            inputPanel.Children.Add(_input);
            DockPanel.SetDock(inputPanel, Dock.Top);
            panel.Children.Add(inputPanel);

            _list = new ListBox { FontSize = 12 };
            IdeTheme.Bind(_list, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            panel.Children.Add(_list);
            Content = panel;

            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _debounce.Tick += (s, e) => { _debounce.Stop(); DoSearch(); };
            _input.TextChanged += (s, e) => { _debounce.Stop(); _debounce.Start(); };
            _input.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter && _results.Count > 0) { NavigateTo(0); }
                if (e.Key == Key.Escape) Close();
            };
            _list.MouseDoubleClick += (s, e) => { int idx = _list.SelectedIndex; if (idx >= 0) NavigateTo(idx); };
            Loaded += (s, e) => _input.Focus();
        }

        private void DoSearch()
        {
            string q = _input.Text.Trim();
            _list.Items.Clear();
            if (string.IsNullOrEmpty(q)) return;
            _results = _search.Search(q);
            foreach (var r in _results)
                _list.Items.Add(string.Format("[{0}] {1} — {2}", r.Kind, r.Name, r.FileDisplay));
            if (_results.Count == 0) _list.Items.Add("（未找到匹配的符号）");
        }

        private void NavigateTo(int idx)
        {
            if (idx < 0 || idx >= _results.Count) return;
            var r = _results[idx];
            OnNavigate?.Invoke(r.File, r.Line);
            Close();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  86. File Watcher 文件监视 — 参考: src/vs/platform/files/
    //  VS Code: file system watcher for external changes.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 文件监视服务。对应 VS Code 的 FileWatcher。
    /// 监视工作区文件变化，通知编辑器刷新。
    /// </summary>
    public sealed class FileWatcherService : IDisposable
    {
        private static readonly Lazy<FileWatcherService> _instance = new Lazy<FileWatcherService>(() => new FileWatcherService());
        public static FileWatcherService Instance => _instance.Value;

        private FileSystemWatcher _watcher;
        private readonly HashSet<string> _watchedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public Action<string, WatcherChangeTypes> OnFileChanged { get; set; }

        private FileWatcherService() { }

        public void Watch(string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            if (_watchedPaths.Contains(path)) return;
            _watchedPaths.Add(path);

            if (_watcher == null)
            {
                _watcher = new FileSystemWatcher
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                _watcher.Changed += (s, e) => OnFileChanged?.Invoke(e.FullPath, WatcherChangeTypes.Changed);
                _watcher.Created += (s, e) => OnFileChanged?.Invoke(e.FullPath, WatcherChangeTypes.Created);
                _watcher.Deleted += (s, e) => OnFileChanged?.Invoke(e.FullPath, WatcherChangeTypes.Deleted);
                _watcher.Renamed += (s, e) => { OnFileChanged?.Invoke(e.OldFullPath, WatcherChangeTypes.Deleted); OnFileChanged?.Invoke(e.FullPath, WatcherChangeTypes.Created); };
            }

            try
            {
                _watcher.Path = path;
                _watcher.EnableRaisingEvents = true;
            }
            catch { }
        }

        public void StopWatching(string path)
        {
            _watchedPaths.Remove(path);
            if (_watchedPaths.Count == 0 && _watcher != null)
                _watcher.EnableRaisingEvents = false;
        }

        public void Dispose()
        {
            _watcher?.Dispose();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  87. Selection Clipboard 选择剪贴板 — 参考: src/vs/editor/contrib/clipboard/
    //  VS Code: Linux-style middle-click selection clipboard.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 选区剪贴板。对应 VS Code 的 SelectionClipboard。
    /// 中键粘贴选中文本（Linux 风格）。
    /// </summary>
    public sealed class SelectionClipboardController
    {
        private readonly TextEditor _editor;
        private string _selectionText;

        public SelectionClipboardController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.SelectionChanged += (s, e) =>
            {
                var sel = editor.TextArea.Selection;
                _selectionText = sel.IsEmpty ? null : sel.GetText();
            };
            editor.TextArea.PreviewMouseUp += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_selectionText))
                {
                    var pos = editor.TextArea.TextView.GetPosition(e.GetPosition(editor.TextArea.TextView));
                    if (pos.HasValue)
                    {
                        int offset = editor.Document.GetOffset(pos.Value.Location);
                        editor.Document.Insert(offset, _selectionText);
                        e.Handled = true;
                    }
                }
            };
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  88. Semantic Highlighting 语义高亮 — 参考: src/vs/editor/contrib/semanticTokens/
    //  VS Code: semantic token based highlighting.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 语义高亮渲染器。对应 VS Code 的 SemanticTokensProvider。
    /// 基于语义信息（而非语法）高亮代码。
    /// </summary>
    public sealed class SemanticHighlighter : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        private readonly Dictionary<string, Color> _tokenColors = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase)
        {
            { "function", Color.FromRgb(220, 220, 170) },
            { "variable", Color.FromRgb(156, 220, 254) },
            { "class", Color.FromRgb(78, 201, 176) },
            { "type", Color.FromRgb(78, 201, 176) },
            { "keyword", Color.FromRgb(86, 156, 214) },
            { "string", Color.FromRgb(206, 145, 120) },
            { "number", Color.FromRgb(181, 206, 168) },
            { "comment", Color.FromRgb(106, 153, 85) },
            { "macro", Color.FromRgb(197, 134, 192) },
            { "constant", Color.FromRgb(78, 201, 176) },
        };

        public KnownLayer Layer => KnownLayer.Background;
        
        public SemanticHighlighter(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextView.BackgroundRenderers.Add(this);
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid || _editor?.Document == null) return;

            var ce = _editor as CodeEditor;
            bool isLisp = ce != null && string.Equals(ce.CodeLanguage, "lisp", StringComparison.OrdinalIgnoreCase);

            foreach (var vl in textView.VisualLines)
            {
                int ln = vl.FirstDocumentLine.LineNumber;
                var dl = textView.Document.GetLineByNumber(ln);
                string text = textView.Document.GetText(dl);

                // 简化语义高亮：高亮 LISP 的 defun/defvar 名
                if (isLisp)
                {
                    HighlightPattern(drawingContext, vl, ln, text, @"\(defun\s+(\S+)", "function");
                    HighlightPattern(drawingContext, vl, ln, text, @"\(defvar\s+(\S+)", "variable");
                    HighlightPattern(drawingContext, vl, ln, text, @"\(defmacro\s+(\S+)", "macro");
                    HighlightPattern(drawingContext, vl, ln, text, @"\(defcustom\s+(\S+)", "variable");
                }
                else
                {
                    HighlightPattern(drawingContext, vl, ln, text, @"\b(class|struct|interface)\s+(\w+)", "class");
                    HighlightPattern(drawingContext, vl, ln, text, @"\b(void|bool|int|string|double|float)\s+(\w+)\s*\(", "function");
                }
            }
        }

        private void HighlightPattern(DrawingContext dc, VisualLine vl, int lineNum, string text, string pattern, string tokenType)
        {
            if (!_tokenColors.TryGetValue(tokenType, out var color)) return;
            var brush = new SolidColorBrush(Color.FromArgb(40, color.R, color.G, color.B));
            brush.Freeze();

            foreach (Match m in Regex.Matches(text, pattern))
            {
                if (m.Groups.Count < 2) continue;
                var capture = m.Groups[2];
                try
                {
                    var p1 = vl.GetVisualPosition(capture.Index + 1, VisualYPosition.TextTop);
                    var p2 = vl.GetVisualPosition(capture.Index + capture.Length + 1, VisualYPosition.TextTop);
                    dc.DrawRectangle(brush, null, new Rect(p1, new Point(p2.X, p1.Y + vl.Height)));
                }
                catch { }
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  89. In Place Replace 原地替换 — 参考: src/vs/editor/contrib/inPlaceReplace/
    //  VS Code: Ctrl+Shift+, / Ctrl+Shift+. cycle through values.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 原地替换控制器。对应 VS Code 的 InPlaceReplaceController。
    /// 在 true/false, 0/1, on/off 等值之间循环替换。
    /// </summary>
#if false // DUPLICATE InPlaceReplaceController
    public sealed class InPlaceReplaceController
    {
        private readonly TextEditor _editor;
        private static readonly Dictionary<string, string[]> Cycles = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "true", new[] { "true", "false" } },
            { "false", new[] { "false", "true" } },
            { "on", new[] { "on", "off" } },
            { "off", new[] { "off", "on" } },
            { "yes", new[] { "yes", "no" } },
            { "no", new[] { "no", "yes" } },
            { "0", new[] { "0", "1" } },
            { "1", new[] { "1", "0" } },
            { "public", new[] { "public", "private", "protected", "internal" } },
            { "private", new[] { "private", "protected", "internal", "public" } },
            { "protected", new[] { "protected", "internal", "public", "private" } },
            { "internal", new[] { "internal", "public", "private", "protected" } },
            { "let", new[] { "let", "const", "var" } },
            { "const", new[] { "const", "var", "let" } },
            { "var", new[] { "var", "let", "const" } },
        };

        public InPlaceReplaceController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        }

        /// <summary>Ctrl+Shift+.：下一个值。</summary>
        public void ReplaceNext()
        {
            var word = GetWordAtCaret();
            if (word == null) return;
            if (Cycles.TryGetValue(word, out var cycle))
            {
                int idx = Array.IndexOf(cycle, word);
                string next = cycle[(idx + 1) % cycle.Length];
                ReplaceWordAtCaret(next);
            }
        }

        /// <summary>Ctrl+Shift+,：上一个值。</summary>
        public void ReplacePrevious()
        {
            var word = GetWordAtCaret();
            if (word == null) return;
            if (Cycles.TryGetValue(word, out var cycle))
            {
                int idx = Array.IndexOf(cycle, word);
                string prev = cycle[(idx - 1 + cycle.Length) % cycle.Length];
                ReplaceWordAtCaret(prev);
            }
        }

        private string GetWordAtCaret()
        {
            var doc = _editor.Document;
            int o = _editor.TextArea.Caret.Offset, s = o, e = o;
            while (s > 0 && IsSym(doc.GetCharAt(s - 1))) s--;
            while (e < doc.TextLength && IsSym(doc.GetCharAt(e))) e++;
            return s >= e ? null : doc.GetText(s, e - s);
        }

        private void ReplaceWordAtCaret(string newText)
        {
            var doc = _editor.Document;
            int o = _editor.TextArea.Caret.Offset, s = o, e = o;
            while (s > 0 && IsSym(doc.GetCharAt(s - 1))) s--;
            while (e < doc.TextLength && IsSym(doc.GetCharAt(e))) e++;
            if (s < e) doc.Replace(s, e - s, newText);
        }

        private static bool IsSym(char c) => char.IsLetterOrDigit(c) || c == '_';
    }
#endif // InPlaceReplaceController

    // ════════════════════════════════════════════════════════════════
    //  90. Anchor Select 锚点选择 — 参考: src/vs/editor/contrib/anchorSelect/
    //  VS Code: set anchor, select from anchor to cursor.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 锚点选择控制器。对应 VS Code 的 AnchorSelectController。
    /// 设置锚点后从锚点到光标位置选区。
    /// </summary>
#if false // DUPLICATE AnchorSelectController
    public sealed class AnchorSelectController
    {
        private readonly TextEditor _editor;
        private int? _anchorOffset;

        public AnchorSelectController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        }

        public void SetAnchor()
        {
            _anchorOffset = _editor.TextArea.Caret.Offset;
            NotificationService.Instance.Info("已设置锚点: 行 " + _editor.TextArea.Caret.Line);
        }

        public void SelectToAnchor()
        {
            if (!_anchorOffset.HasValue) { NotificationService.Instance.Info("请先设置锚点"); return; }
            int caret = _editor.TextArea.Caret.Offset;
            int start = Math.Min(_anchorOffset.Value, caret);
            int end = Math.Max(_anchorOffset.Value, caret);
            _editor.Select(start, end - start);
            _editor.ScrollToLine(_editor.Document.GetLineByOffset(start).LineNumber);
        }

        public void CancelAnchor()
        {
            _anchorOffset = null;
            NotificationService.Instance.Info("已取消锚点");
        }

        public bool HasAnchor => _anchorOffset.HasValue;
    }
#endif // AnchorSelectController

    // ════════════════════════════════════════════════════════════════
    //  91. Cursor Undo 光标撤销 — 参考: src/vs/editor/contrib/cursorUndo/
    //  VS Code: Ctrl+U undo cursor position.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 光标撤销控制器。对应 VS Code 的 CursorUndoController。
    /// 记录光标位置历史，Ctrl+U 回退。
    /// </summary>
#if false // DUPLICATE CursorUndoController
    public sealed class CursorUndoController
    {
        private readonly TextEditor _editor;
        private readonly Stack<(int line, int column)> _history = new Stack<(int, int)>();
        private const int MaxHistory = 50;

        public CursorUndoController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.Caret.PositionChanged += (s, e) =>
            {
                if (_history.Count == 0 || _history.Peek().line != editor.TextArea.Caret.Line || _history.Peek().column != editor.TextArea.Caret.Column)
                {
                    _history.Push((editor.TextArea.Caret.Line, editor.TextArea.Caret.Column));
                    if (_history.Count > MaxHistory) { var arr = _history.ToArray(); _history.Clear(); for (int i = arr.Length - 1; i >= 0; i--) _history.Push(arr[i]); }
                }
            };
        }

        /// <summary>Ctrl+U：光标回退。</summary>
        public void Undo()
        {
            if (_history.Count > 1)
            {
                _history.Pop(); // 弹出当前位置
                var (line, col) = _history.Peek();
                _editor.TextArea.Caret.Line = line;
                _editor.TextArea.Caret.Column = col;
                _editor.TextArea.Caret.BringCaretToView();
            }
        }
    }
#endif // CursorUndoController

    // ════════════════════════════════════════════════════════════════
    //  92. Toggle Tab Focus Mode — 参考: src/vs/editor/contrib/toggleTabFocusMode/
    //  VS Code: Ctrl+M toggle tab moves focus vs. inserts tab.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// Tab 焦点模式切换。对应 VS Code 的 ToggleTabFocusModeAction。
    /// Ctrl+M 切换 Tab 键是插入 Tab 还是移动焦点。
    /// </summary>
#if false // DUPLICATE TabFocusModeController
    public sealed class TabFocusModeController
    {
        private static bool _tabMovesFocus = false;
        public static bool TabMovesFocus => _tabMovesFocus;

        public static void Toggle()
        {
            _tabMovesFocus = !_tabMovesFocus;
            NotificationService.Instance.Info("Tab 键" + (_tabMovesFocus ? "移动焦点" : "插入 Tab") + "（Ctrl+M 切换）");
        }
    }
#endif // TabFocusModeController

    // ════════════════════════════════════════════════════════════════
    //  93. Long Lines Helper 长行处理 — 参考: src/vs/editor/contrib/longLinesHelper/
    //  VS Code: handle very long lines efficiently.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 长行警告渲染器。对应 VS Code 的 LongLinesHelper。
    /// 在超过指定列数的行末显示警告标记。
    /// </summary>
    public sealed class LongLinesWarningRenderer : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        public int MaxLineLength { get; set; } = 1000;

        public KnownLayer Layer => KnownLayer.Background;
        
        public LongLinesWarningRenderer(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextView.BackgroundRenderers.Add(this);
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid || _editor?.Document == null) return;
            var brush = new SolidColorBrush(Color.FromArgb(20, 255, 0, 0)); brush.Freeze();

            foreach (var vl in textView.VisualLines)
            {
                int ln = vl.FirstDocumentLine.LineNumber;
                var dl = textView.Document.GetLineByNumber(ln);
                string text = textView.Document.GetText(dl);
                if (text.Length > MaxLineLength)
                {
                    try
                    {
                        var pos = vl.GetVisualPosition(MaxLineLength + 1, VisualYPosition.TextTop);
                        double yT = vl.GetVisualPosition(1, VisualYPosition.TextTop).Y;
                        double yB = yT + vl.Height;
                        drawingContext.DrawRectangle(brush, null, new Rect(pos.X, yT, textView.ActualWidth - pos.X, yB - yT));
                    }
                    catch { }
                }
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  94. Word Operations 词操作 — 参考: src/vs/editor/contrib/wordOperations/
    //  VS Code: Ctrl+Backspace/Delete delete word, Ctrl+Left/Right move by word.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 词操作控制器。对应 VS Code 的 WordOperations。
    /// Ctrl+Backspace 删除前一个词，Ctrl+Delete 删除后一个词。
    /// </summary>
#if false // DUPLICATE WordOperationsController
    public sealed class WordOperationsController
    {
        private readonly TextEditor _editor;

        public WordOperationsController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        }

        /// <summary>Ctrl+Backspace：删除前一个词。</summary>
        public void DeleteWordLeft()
        {
            var doc = _editor.Document;
            var caret = _editor.TextArea.Caret;
            int end = caret.Offset;
            int start = end;
            while (start > 0 && char.IsWhiteSpace(doc.GetCharAt(start - 1))) start--;
            while (start > 0 && IsWordChar(doc.GetCharAt(start - 1))) start--;
            if (start < end) doc.Remove(start, end - start);
        }

        /// <summary>Ctrl+Delete：删除后一个词。</summary>
        public void DeleteWordRight()
        {
            var doc = _editor.Document;
            var caret = _editor.TextArea.Caret;
            int start = caret.Offset;
            int end = start;
            while (end < doc.TextLength && char.IsWhiteSpace(doc.GetCharAt(end))) end++;
            while (end < doc.TextLength && IsWordChar(doc.GetCharAt(end))) end++;
            if (start < end) doc.Remove(start, end - start);
        }

        /// <summary>Ctrl+Left：移动到前一个词开头。</summary>
        public void MoveWordLeft()
        {
            var doc = _editor.Document;
            var caret = _editor.TextArea.Caret;
            int pos = caret.Offset;
            while (pos > 0 && char.IsWhiteSpace(doc.GetCharAt(pos - 1))) pos--;
            while (pos > 0 && IsWordChar(doc.GetCharAt(pos - 1))) pos--;
            var loc = doc.GetLocation(pos);
            caret.Line = loc.Line; caret.Column = loc.Column;
        }

        /// <summary>Ctrl+Right：移动到后一个词开头。</summary>
        public void MoveWordRight()
        {
            var doc = _editor.Document;
            var caret = _editor.TextArea.Caret;
            int pos = caret.Offset;
            while (pos < doc.TextLength && IsWordChar(doc.GetCharAt(pos))) pos++;
            while (pos < doc.TextLength && char.IsWhiteSpace(doc.GetCharAt(pos))) pos++;
            var loc = doc.GetLocation(pos);
            caret.Line = loc.Line; caret.Column = loc.Column;
        }

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';
    }
#endif // WordOperationsController
}
