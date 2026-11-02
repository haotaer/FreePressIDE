﻿using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
using System.Windows.Threading;
using FreePressIde.Features;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  532. Walkthrough / Welcome Page — 新手引导页
    //     参考: VS Code Getting Started / Walkthroughs
    // ════════════════════════════════════════════════════════════════

    public sealed class WalkthroughStep
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string MediaPath { get; set; }
        public string Category { get; set; }
        public Action OnActivate { get; set; }
        public bool IsCompleted { get; set; }
    }

    public sealed class WalkthroughService
    {
        private static readonly Lazy<WalkthroughService> _instance = new Lazy<WalkthroughService>(() => new WalkthroughService());
        public static WalkthroughService Instance => _instance.Value;
        private readonly List<WalkthroughStep> _steps = new List<WalkthroughStep>();
        private readonly HashSet<string> _completed = new HashSet<string>();
        private WalkthroughService() { LoadDefaults(); }

        private void LoadDefaults()
        {
            void Add(string id, string title, string desc, string cat) =>
                _steps.Add(new WalkthroughStep { Id = id, Title = title, Description = desc, Category = cat });

            Add("start.openFolder", "打开项目文件夹", "点击文件 → 打开文件夹，选择你的项目根目录。", "开始");
            Add("start.newFile", "新建文件", "Ctrl+N 创建新文件，支持 .cs / .lsp / .cpp / .xaml。", "开始");
            Add("start.commandPalette", "命令面板", "Ctrl+Shift+P 打开命令面板，搜索并执行任意命令。", "开始");
            Add("start.terminal", "集成终端", "Ctrl+` 打开终端，直接在 IDE 内执行命令。", "开始");
            Add("lisp.format", "LISP 格式化", "Ctrl+Shift+L 格式化 AutoLISP 代码。", "LISP 开发");
            Add("lisp.check", "LISP 语法检查", "保存 .lsp 文件时自动检查语法。", "LISP 开发");
            Add("lisp.debug", "LISP 调试", "设置断点并 F5 启动 LISP 调试器。", "LISP 开发");
            Add("cad.netload", "CAD 插件加载", "Ctrl+Shift+N 将编译后的 DLL NETLOAD 到 AutoCAD。", "CAD 开发");
            Add("cad.multiBuild", "多版本编译", "项目属性中启用 CAD 多版本编译，一次编译多版本输出。", "CAD 开发");
            Add("nx.journal", "NX Journal 运行", "工具 → NX → 运行 Journal 执行 NXOpen 程序。", "UG(NX) 开发");
            Add("xaml.designer", "XAML 设计器", "双击 .xaml 文件打开可视化设计器。", "界面设计");
            Add("dcl.designer", "DCL 设计器", "工具 → DCL 设计器 创建 AutoCAD 对话框。", "界面设计");
            Add("ai.complete", "AI 代码补全", "输入代码时 AI 自动提供补全建议。", "AI 功能");
            Add("ai.review", "AI 代码审查", "右键编辑器 → AI 审查代码。", "AI 功能");
            Add("git.commit", "Git 提交", "Ctrl+Shift+G 打开源代码管理面板。", "版本控制");
        }

        public List<WalkthroughStep> GetSteps() => _steps.ToList();
        public List<WalkthroughStep> GetByCategory(string cat) => _steps.Where(s => s.Category == cat).ToList();
        public List<string> GetCategories() => _steps.Select(s => s.Category).Distinct().OrderBy(c => c).ToList();
        public void MarkCompleted(string id) { _completed.Add(id); var step = _steps.FirstOrDefault(s => s.Id == id); if (step != null) step.IsCompleted = true; }
        public int CompletedCount => _completed.Count;
        public int TotalSteps => _steps.Count;
        public double Progress => TotalSteps > 0 ? (double)CompletedCount / TotalSteps : 0;
    }

    // ════════════════════════════════════════════════════════════════
    //  533. Interactive Playground — 交互式学习场
    //     参考: VS Code Interactive Playground
    // ════════════════════════════════════════════════════════════════

    public sealed class PlaygroundExercise
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Language { get; set; }
        public string Description { get; set; }
        public string InitialCode { get; set; }
        public string ExpectedOutput { get; set; }
        public string Hint { get; set; }
        public string Solution { get; set; }
    }

    public sealed class InteractivePlayground : Window
    {
        private readonly List<PlaygroundExercise> _exercises = new List<PlaygroundExercise>();
        private readonly ListBox _exerciseList;
        private readonly TextBox _codeBox;
        private readonly TextBox _outputBox;
        private readonly TextBlock _descBlock;

        public InteractivePlayground()
        {
            Title = "交互式学习场"; Width = 900; Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            IdeTheme.Apply(this);
            LoadExercises();

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _exerciseList = new ListBox { Margin = new Thickness(4) };
            IdeTheme.List(_exerciseList);
            foreach (var ex in _exercises) _exerciseList.Items.Add(ex.Title);
            _exerciseList.SelectedIndex = 0;
            _exerciseList.SelectionChanged += (s, e) => ShowExercise();
            grid.Children.Add(_exerciseList);

            var rightPanel = new StackPanel { Margin = new Thickness(8) };
            _descBlock = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), FontWeight = FontWeights.Bold };
            IdeTheme.Fore(_descBlock);
            rightPanel.Children.Add(_descBlock);

            _codeBox = new TextBox
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 200,
                Margin = new Thickness(0, 0, 0, 8)
            };
            IdeTheme.Input(_codeBox);
            rightPanel.Children.Add(_codeBox);

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var runBtn = new Button { Content = "▶ 运行", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
            runBtn.Click += (s, e) => RunExercise();
            btnRow.Children.Add(runBtn);
            var hintBtn = new Button { Content = "提示", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
            hintBtn.Click += (s, e) => { var ex = GetCurrentExercise(); if (ex != null) _outputBox.Text = "提示: " + ex.Hint; };
            btnRow.Children.Add(hintBtn);
            var solBtn = new Button { Content = "答案", Padding = new Thickness(12, 4, 12, 4) };
            solBtn.Click += (s, e) => { var ex = GetCurrentExercise(); if (ex != null) _codeBox.Text = ex.Solution; };
            btnRow.Children.Add(solBtn);
            rightPanel.Children.Add(btnRow);

            _outputBox = new TextBox
            {
                IsReadOnly = true,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                AcceptsReturn = true,
                Height = 150,
                Background = new SolidColorBrush(Color.FromRgb(30, 30, 30)),
                Foreground = new SolidColorBrush(Color.FromRgb(220, 220, 220))
            };
            rightPanel.Children.Add(_outputBox);
            grid.Children.Add(rightPanel);
            Grid.SetColumn(rightPanel, 1);
            Content = grid;
            ShowExercise();
        }

        private void LoadExercises()
        {
            _exercises.Add(new PlaygroundExercise
            {
                Id = "lisp.hello", Title = "LISP: Hello World", Language = "lisp",
                Description = "编写一个 AutoLISP 命令，在命令行输出 \"Hello FreePressIDE!\"",
                InitialCode = "(defun c:hello ()\n  ; 在这里写代码\n)",
                ExpectedOutput = "Hello FreePressIDE!",
                Hint = "使用 (princ) 或 (alert) 输出文本",
                Solution = "(defun c:hello ()\n  (princ \"\\nHello FreePressIDE!\")\n  (princ)\n)"
            });
            _exercises.Add(new PlaygroundExercise
            {
                Id = "lisp.ssget", Title = "LISP: 选择集", Language = "lisp",
                Description = "选择所有 INSERT 图元并统计数量",
                InitialCode = "(defun c:count-blocks ( / ss cnt)\n  ; 在这里写代码\n)",
                ExpectedOutput = "块引用数量: N",
                Hint = "使用 (ssget '((0 . \"INSERT\"))) 和 (sslength)",
                Solution = "(defun c:count-blocks ( / ss cnt)\n  (setq ss (ssget '((0 . \"INSERT\"))))\n  (setq cnt (sslength ss))\n  (princ (strcat \"\\n块引用数量: \" (itoa cnt)))\n  (princ)\n)"
            });
            _exercises.Add(new PlaygroundExercise
            {
                Id = "cs.property", Title = "C#: 属性与构造函数", Language = "csharp",
                Description = "定义一个 Person 类，包含 Name 和 Age 属性，以及构造函数",
                InitialCode = "// 定义 Person 类\n",
                ExpectedOutput = "Name=张三, Age=25",
                Hint = "使用自动属性 public string Name { get; set; }",
                Solution = "public class Person\n{\n    public string Name { get; set; }\n    public int Age { get; set; }\n    public Person(string name, int age)\n    {\n        Name = name;\n        Age = age;\n    }\n}"
            });
            _exercises.Add(new PlaygroundExercise
            {
                Id = "arx.entry", Title = "C++: ARX 入口", Language = "cpp",
                Description = "编写 ObjectARX 入口函数 acrxEntryPoint",
                InitialCode = "// ARX 入口\n",
                ExpectedOutput = "ARX loaded successfully",
                Hint = "使用 acrxEntryPoint, 处理 kInitAppMsg/kUnloadAppMsg",
                Solution = "extern \"C\" AcRx::AppRetCode\nacrxEntryPoint(AcRx::AppMsgCode msg, void* pkt)\n{\n    switch (msg)\n    {\n    case AcRx::kInitAppMsg:\n        acrxUnlockApplication(pkt);\n        break;\n    case AcRx::kUnloadAppMsg:\n        break;\n    }\n    return AcRx::kRetOK;\n}"
            });
        }

        private PlaygroundExercise GetCurrentExercise()
        {
            int idx = _exerciseList.SelectedIndex;
            return idx >= 0 && idx < _exercises.Count ? _exercises[idx] : null;
        }

        private void ShowExercise()
        {
            var ex = GetCurrentExercise();
            if (ex == null) return;
            _descBlock.Text = ex.Description;
            _codeBox.Text = ex.InitialCode;
            _outputBox.Text = "";
        }

        private void RunExercise()
        {
            var ex = GetCurrentExercise();
            if (ex == null) return;
            _outputBox.Text = "代码已执行（模拟）。\n期望输出: " + ex.ExpectedOutput;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  534. Semantic Tokens Provider — 语义高亮令牌
    //     参考: VS Code Semantic Tokens (LSP-based highlighting)
    // ════════════════════════════════════════════════════════════════

    public enum SemanticTokenType { Namespace, Class, Method, Property, Variable, Parameter, Keyword, Number, String, Comment, Operator, Macro, Function, TypeParameter, EnumMember, Struct, Event, Modifier }

    public sealed class SemanticToken
    {
        public int Line { get; set; }
        public int StartColumn { get; set; }
        public int Length { get; set; }
        public SemanticTokenType TokenType { get; set; }
        public string[] Modifiers { get; set; }
        public string Color => TokenType switch
        {
            SemanticTokenType.Namespace => "#4EC9B0",
            SemanticTokenType.Class => "#4EC9B0",
            SemanticTokenType.Method => "#DCDCAA",
            SemanticTokenType.Property => "#9CDCFE",
            SemanticTokenType.Variable => "#9CDCFE",
            SemanticTokenType.Parameter => "#9CDCFE",
            SemanticTokenType.Keyword => "#569CD6",
            SemanticTokenType.Number => "#B5CEA8",
            SemanticTokenType.String => "#CE9178",
            SemanticTokenType.Comment => "#6A9955",
            SemanticTokenType.Operator => "#D4D4D4",
            SemanticTokenType.Macro => "#C586C0",
            SemanticTokenType.Function => "#DCDCAA",
            SemanticTokenType.TypeParameter => "#4EC9B0",
            SemanticTokenType.EnumMember => "#4FC1FF",
            SemanticTokenType.Struct => "#4EC9B0",
            SemanticTokenType.Event => "#FFD700",
            _ => "#D4D4D4"
        };
    }

    public sealed class SemanticTokensProvider
    {
        private static readonly Lazy<SemanticTokensProvider> _instance = new Lazy<SemanticTokensProvider>(() => new SemanticTokensProvider());
        public static SemanticTokensProvider Instance => _instance.Value;
        private SemanticTokensProvider() { }

        public List<SemanticToken> Tokenize(string filePath, string[] lines)
        {
            var tokens = new List<SemanticToken>();
            if (lines == null) return tokens;
            var ext = Path.GetExtension(filePath).ToLower();

            if (ext == ".cs") TokenizeCSharp(lines, tokens);
            else if (ext == ".lsp" || ext == ".lisp") TokenizeLisp(lines, tokens);
            else if (ext == ".cpp" || ext == ".h") TokenizeCpp(lines, tokens);

            return tokens;
        }

        private void TokenizeCSharp(string[] lines, List<SemanticToken> tokens)
        {
            var keywords = new HashSet<string> { "public", "private", "protected", "internal", "static", "void", "class", "struct", "interface", "enum", "record", "return", "if", "else", "for", "foreach", "while", "switch", "case", "break", "continue", "new", "var", "using", "namespace", "try", "catch", "finally", "throw", "async", "await", "override", "virtual", "abstract", "sealed", "readonly", "const", "null", "true", "false", "this", "base", "in", "out", "ref" };
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var matches = Regex.Matches(line, @"\b(\w+)\b|\""[^""]*\""|//[^\n]*|\d+(?:\.\d+)?");
                foreach (Match m in matches)
                {
                    if (m.Value.StartsWith("//"))
                    {
                        tokens.Add(new SemanticToken { Line = i, StartColumn = m.Index, Length = m.Length, TokenType = SemanticTokenType.Comment });
                        continue;
                    }
                    if (m.Value.StartsWith("\""))
                    {
                        tokens.Add(new SemanticToken { Line = i, StartColumn = m.Index, Length = m.Length, TokenType = SemanticTokenType.String });
                        continue;
                    }
                    if (char.IsDigit(m.Value[0]))
                    {
                        tokens.Add(new SemanticToken { Line = i, StartColumn = m.Index, Length = m.Length, TokenType = SemanticTokenType.Number });
                        continue;
                    }
                    if (keywords.Contains(m.Value))
                        tokens.Add(new SemanticToken { Line = i, StartColumn = m.Index, Length = m.Length, TokenType = SemanticTokenType.Keyword });
                }
            }
        }

        private void TokenizeLisp(string[] lines, List<SemanticToken> tokens)
        {
            var keywords = new HashSet<string> { "defun", "setq", "if", "progn", "while", "foreach", "repeat", "cond", "lambda", "and", "or", "not", "princ", "alert", "entget", "entmod", "ssget", "sslength", "command", "vl-load-com", "vlax-get", "vlax-put", "vlax-invoke" };
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith(";"))
                {
                    tokens.Add(new SemanticToken { Line = i, StartColumn = 0, Length = line.Length, TokenType = SemanticTokenType.Comment });
                    continue;
                }
                var matches = Regex.Matches(line, @"\b(\w+)\b|\""[^""]*\""|;[^\n]*");
                foreach (Match m in matches)
                {
                    if (m.Value.StartsWith(";"))
                    {
                        tokens.Add(new SemanticToken { Line = i, StartColumn = m.Index, Length = m.Length, TokenType = SemanticTokenType.Comment });
                        continue;
                    }
                    if (m.Value.StartsWith("\""))
                    {
                        tokens.Add(new SemanticToken { Line = i, StartColumn = m.Index, Length = m.Length, TokenType = SemanticTokenType.String });
                        continue;
                    }
                    if (keywords.Contains(m.Value))
                        tokens.Add(new SemanticToken { Line = i, StartColumn = m.Index, Length = m.Length, TokenType = SemanticTokenType.Keyword });
                }
            }
        }

        private void TokenizeCpp(string[] lines, List<SemanticToken> tokens)
        {
            var keywords = new HashSet<string> { "int", "void", "char", "double", "float", "bool", "class", "struct", "public", "private", "protected", "virtual", "static", "const", "return", "if", "else", "for", "while", "switch", "case", "break", "continue", "new", "delete", "include", "define", "ifdef", "ifndef", "endif", "extern", "namespace", "using", "template", "typename", "try", "catch", "throw", "nullptr", "true", "false", "this", "auto" };
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//"))
                {
                    tokens.Add(new SemanticToken { Line = i, StartColumn = 0, Length = line.Length, TokenType = SemanticTokenType.Comment });
                    continue;
                }
                var matches = Regex.Matches(line, @"\b(\w+)\b|\""[^""]*\""|//[^\n]*|#\w+");
                foreach (Match m in matches)
                {
                    if (m.Value.StartsWith("//") || m.Value.StartsWith("#"))
                    {
                        tokens.Add(new SemanticToken { Line = i, StartColumn = m.Index, Length = m.Length, TokenType = SemanticTokenType.Comment });
                        continue;
                    }
                    if (m.Value.StartsWith("\""))
                    {
                        tokens.Add(new SemanticToken { Line = i, StartColumn = m.Index, Length = m.Length, TokenType = SemanticTokenType.String });
                        continue;
                    }
                    if (keywords.Contains(m.Value))
                        tokens.Add(new SemanticToken { Line = i, StartColumn = m.Index, Length = m.Length, TokenType = SemanticTokenType.Keyword });
                }
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  535. Linked Editing — 联动编辑
    //     参考: VS Code Linked Editing (同步修改匹配的标签/括号)
    // ════════════════════════════════════════════════════════════════

    public sealed class LinkedEditingProvider
    {
        private static readonly Lazy<LinkedEditingProvider> _instance = new Lazy<LinkedEditingProvider>(() => new LinkedEditingProvider());
        public static LinkedEditingProvider Instance => _instance.Value;
        private LinkedEditingProvider() { }

        public List<(int Start, int End)> FindLinkedRanges(string text, int cursorPosition)
        {
            var ranges = new List<(int Start, int End)>();
            if (string.IsNullOrEmpty(text) || cursorPosition < 0 || cursorPosition >= text.Length)
                return ranges;

            // XML/HTML 标签联动
            foreach (Match m in Regex.Matches(text, @"</?(\w+)[^>]*>"))
            {
                if (cursorPosition >= m.Index && cursorPosition <= m.Index + m.Length)
                {
                    var tagName = m.Groups[1].Value;
                    // 找匹配的结束标签
                    var closeTagPattern = "</" + tagName + ">";
                    var closeMatch = Regex.Match(text, closeTagPattern);
                    if (closeMatch.Success)
                    {
                        ranges.Add((m.Index, m.Index + m.Length));
                        ranges.Add((closeMatch.Index, closeMatch.Index + closeMatch.Length));
                    }
                }
            }

            // 括号联动
            char ch = text[cursorPosition];
            if (ch == '(' || ch == ')')
            {
                var openIdx = text.LastIndexOf('(', cursorPosition);
                var closeIdx = text.IndexOf(')', cursorPosition);
                if (openIdx >= 0 && closeIdx >= 0)
                {
                    ranges.Add((openIdx, openIdx + 1));
                    ranges.Add((closeIdx, closeIdx + 1));
                }
            }
            if (ch == '{' || ch == '}')
            {
                var openIdx = text.LastIndexOf('{', cursorPosition);
                var closeIdx = text.IndexOf('}', cursorPosition);
                if (openIdx >= 0 && closeIdx >= 0)
                {
                    ranges.Add((openIdx, openIdx + 1));
                    ranges.Add((closeIdx, closeIdx + 1));
                }
            }
            return ranges;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  536. Inline Hints — 内联提示
    //     参考: VS Code Inlay Hints
    // ════════════════════════════════════════════════════════════════

    public sealed class InlineHint
    {
        public int Line { get; set; }
        public int Column { get; set; }
        public string Label { get; set; }
        public string Kind { get; set; } // Type, Parameter, Return
        public string Padding { get; set; } = " ";
    }

    public sealed class InlineHintProvider
    {
        private static readonly Lazy<InlineHintProvider> _instance = new Lazy<InlineHintProvider>(() => new InlineHintProvider());
        public static InlineHintProvider Instance => _instance.Value;
        private InlineHintProvider() { }

        public List<InlineHint> GetHints(string filePath, string[] lines)
        {
            var hints = new List<InlineHint>();
            if (lines == null) return hints;
            var ext = Path.GetExtension(filePath).ToLower();

            if (ext == ".cs")
            {
                for (int i = 0; i < lines.Length; i++)
                {
                    // var 推断类型提示
                    var varMatch = Regex.Match(lines[i], @"var\s+(\w+)\s*=\s*(.+?);");
                    if (varMatch.Success)
                    {
                        var value = varMatch.Groups[2].Value.Trim();
                        var inferredType = InferTypeFromValue(value);
                        if (inferredType != null)
                            hints.Add(new InlineHint { Line = i, Column = varMatch.Index + 3, Label = ":" + inferredType, Kind = "Type" });
                    }
                    // 参数名提示
                    var callMatch = Regex.Match(lines[i], @"(\w+)\.(\w+)\(([^)]*)\)");
                    if (callMatch.Success)
                    {
                        var args = callMatch.Groups[3].Value.Split(',', StringSplitOptions.RemoveEmptyEntries);
                        for (int a = 0; a < args.Length; a++)
                        {
                            var arg = args[a].Trim();
                            if (!string.IsNullOrEmpty(arg) && !arg.StartsWith("\""))
                                hints.Add(new InlineHint { Line = i, Column = callMatch.Groups[3].Index, Label = "param" + (a + 1) + ":", Kind = "Parameter" });
                        }
                    }
                }
            }
            else if (ext == ".lsp" || ext == ".lisp")
            {
                for (int i = 0; i < lines.Length; i++)
                {
                    // defun 参数提示
                    var defMatch = Regex.Match(lines[i], @"\(defun\s+c?:?(\S+)\s*\(([^)]*)\)");
                    if (defMatch.Success)
                    {
                        var args = defMatch.Groups[2].Value.Split(new[] { ' ', '/' }, StringSplitOptions.RemoveEmptyEntries);
                        foreach (var arg in args)
                        {
                            if (!string.IsNullOrEmpty(arg) && arg != "/")
                                hints.Add(new InlineHint { Line = i, Column = defMatch.Index, Label = arg + "→", Kind = "Parameter" });
                        }
                    }
                }
            }
            return hints;
        }

        private string InferTypeFromValue(string value)
        {
            if (int.TryParse(value, out _)) return "int";
            if (double.TryParse(value, out _)) return "double";
            if (bool.TryParse(value, out _)) return "bool";
            if (value.StartsWith("\"")) return "string";
            if (value.StartsWith("new ")) return value.Substring(4).Split('(')[0].Trim();
            return null;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  537. Status Bar Tooltip — 状态栏扩展提示
    // ════════════════════════════════════════════════════════════════

    public sealed class StatusBarTooltipService
    {
        private static readonly Lazy<StatusBarTooltipService> _instance = new Lazy<StatusBarTooltipService>(() => new StatusBarTooltipService());
        public static StatusBarTooltipService Instance => _instance.Value;
        private readonly Dictionary<string, Func<string>> _dynamicTooltips = new Dictionary<string, Func<string>>();
        private StatusBarTooltipService() { }

        public void RegisterDynamicTooltip(string itemId, Func<string> tooltipProvider)
        {
            _dynamicTooltips[itemId] = tooltipProvider;
        }

        public string GetTooltip(string itemId)
        {
            if (_dynamicTooltips.TryGetValue(itemId, out var provider))
                return provider();
            return itemId;
        }

        public void UpdateLanguageStatus(string language, string encoding, string eol)
        {
            StatusBarService.Instance.SetItem("language", language, "当前语言: " + language, "right", 1);
            StatusBarService.Instance.SetItem("encoding", encoding, "文件编码: " + encoding, "right", 2);
            StatusBarService.Instance.SetItem("eol", eol, "行尾序列: " + (eol == "LF" ? "LF (Unix)" : "CRLF (Windows)"), "right", 3);
        }

        public void UpdatePositionStatus(int line, int col, int selectionLen = 0)
        {
            string text = selectionLen > 0
                ? string.Format("Ln {0}, Col {1} ({2} 选定)", line, col, selectionLen)
                : string.Format("Ln {0}, Col {1}", line, col);
            StatusBarService.Instance.SetItem("position", text, "光标位置", "right", 4);
        }

        public void UpdateIndentStatus(int tabSize, bool useSpaces)
        {
            string text = (useSpaces ? "Spaces" : "Tab Size") + ": " + tabSize;
            StatusBarService.Instance.SetItem("indent", text, "缩进: " + text, "right", 5);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  538. Progress Indicator — 进度指示器
    //     参考: VS Code Progress API (window.withProgress)
    // ════════════════════════════════════════════════════════════════

    public sealed class ProgressIndicator
    {
        private static readonly Lazy<ProgressIndicator> _instance = new Lazy<ProgressIndicator>(() => new ProgressIndicator());
        public static ProgressIndicator Instance => _instance.Value;
        private readonly Dictionary<string, Notification> _activeProgress = new Dictionary<string, Notification>();
        private ProgressIndicator() { }

        public string StartProgress(string title, int total = 100)
        {
            var id = Guid.NewGuid().ToString("N");
            var notif = NotificationsService.Instance.Progress(title, 0);
            _activeProgress[id] = notif;
            return id;
        }

        public void UpdateProgress(string id, int percentage, string message = null)
        {
            if (!_activeProgress.TryGetValue(id, out var notif)) return;
            notif.Progress = percentage;
            if (message != null) notif.Message = message;
            NotificationsService.Instance.UpdateProgress(id, percentage);
        }

        public void CompleteProgress(string id, string message = "完成")
        {
            if (!_activeProgress.TryGetValue(id, out var notif)) return;
            notif.Progress = 100;
            notif.Message = message;
            NotificationsService.Instance.UpdateProgress(id, 100);
            NotificationsService.Instance.Dismiss(id);
            _activeProgress.Remove(id);
        }

        public void CancelProgress(string id)
        {
            if (_activeProgress.ContainsKey(id))
            {
                NotificationsService.Instance.Dismiss(id);
                _activeProgress.Remove(id);
            }
        }

        public List<string> GetActiveProgressIds() => _activeProgress.Keys.ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  539. Port Forwarding — 端口转发
    //     参考: VS Code Ports View / Forwarded Ports
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE ForwardedPort
    public sealed class ForwardedPort
    {
        public int LocalPort { get; set; }
        public int RemotePort { get; set; }
        public string Host { get; set; } = "localhost";
        public string Label { get; set; }
        public bool IsActive { get; set; }
        public Process Process { get; set; }
    }
#endif // ForwardedPort

    public sealed class PortForwardingService
    {
        private static readonly Lazy<PortForwardingService> _instance = new Lazy<PortForwardingService>(() => new PortForwardingService());
        public static PortForwardingService Instance => _instance.Value;
        private readonly List<ForwardedPort> _ports = new List<ForwardedPort>();
        public Action<ForwardedPort> OnPortForwarded { get; set; }
        public Action<ForwardedPort> OnPortClosed { get; set; }
        private PortForwardingService() { }

        public ForwardedPort ForwardPort(int localPort, int remotePort = 0, string host = "localhost", string label = null)
        {
            if (remotePort == 0) remotePort = localPort;
            var existing = _ports.FirstOrDefault(p => p.LocalPort == localPort);
            if (existing != null) return existing;

            var port = new ForwardedPort
            {
                LocalPort = localPort,
                RemotePort = remotePort,
                Protocol = host ?? "localhost",
                Label = label ?? (host + ":" + remotePort + " → localhost:" + localPort),
                IsActive = true
            };
            _ports.Add(port);
            OnPortForwarded?.Invoke(port);
            return port;
        }

        public void ClosePort(int localPort)
        {
            var port = _ports.FirstOrDefault(p => p.LocalPort == localPort);
            if (port == null) return;
            port.IsActive = false;
            _ports.Remove(port);
            OnPortClosed?.Invoke(port);
        }

        public List<ForwardedPort> GetForwardedPorts() => _ports.ToList();

        public List<int> GetListeningPorts()
        {
            var ports = new List<int>();
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "netstat",
                    Arguments = "-ano",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                using var p = Process.Start(psi);
                if (p == null) return ports;
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(5000);
                foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (line.Contains("LISTENING"))
                    {
                        var match = Regex.Match(line, @":(\d+)\s");
                        if (match.Success && int.TryParse(match.Groups[1].Value, out var port))
                            ports.Add(port);
                    }
                }
            }
            catch { }
            return ports.Distinct().OrderBy(p => p).ToList();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  540. Session Share — 协作会话共享
    //     参考: VS Code Live Share
    // ════════════════════════════════════════════════════════════════

    public sealed class SessionShareInfo
    {
        public string SessionId { get; set; }
        public string JoinLink { get; set; }
        public string HostName { get; set; }
        public List<string> Participants { get; set; } = new List<string>();
        public bool IsHost { get; set; }
        public DateTime StartedAt { get; set; }
    }

    public sealed class SessionShareService
    {
        private static readonly Lazy<SessionShareService> _instance = new Lazy<SessionShareService>(() => new SessionShareService());
        public static SessionShareService Instance => _instance.Value;
        public SessionShareInfo CurrentSession { get; private set; }
        public Action<SessionShareInfo> OnSessionStarted { get; set; }
        public Action<string> OnParticipantJoined { get; set; }
        public Action<string> OnParticipantLeft { get; set; }
        private SessionShareService() { }

        public SessionShareInfo StartSession(string hostName = null)
        {
            var session = new SessionShareInfo
            {
                SessionId = Guid.NewGuid().ToString("N"),
                JoinLink = "freepress://join/" + Guid.NewGuid().ToString("N"),
                HostName = hostName ?? Environment.UserName,
                IsHost = true,
                StartedAt = DateTime.Now
            };
            CurrentSession = session;
            OnSessionStarted?.Invoke(session);
            return session;
        }

        public SessionShareInfo JoinSession(string link)
        {
            var session = new SessionShareInfo
            {
                SessionId = link,
                JoinLink = link,
                IsHost = false,
                StartedAt = DateTime.Now
            };
            CurrentSession = session;
            OnSessionStarted?.Invoke(session);
            return session;
        }

        public void LeaveSession()
        {
            if (CurrentSession == null) return;
            CurrentSession = null;
        }

        public void AddParticipant(string name)
        {
            if (CurrentSession == null) return;
            CurrentSession.Participants.Add(name);
            OnParticipantJoined?.Invoke(name);
        }

        public void RemoveParticipant(string name)
        {
            if (CurrentSession == null) return;
            CurrentSession.Participants.Remove(name);
            OnParticipantLeft?.Invoke(name);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  541. Editor Zoom Service — 编辑器缩放服务
    //     参考: VS Code editor.zoomLevel
    // ════════════════════════════════════════════════════════════════

    public sealed class EditorZoomService
    {
        private static readonly Lazy<EditorZoomService> _instance = new Lazy<EditorZoomService>(() => new EditorZoomService());
        public static EditorZoomService Instance => _instance.Value;
        public double ZoomLevel { get; private set; } = 0; // -3 ~ +3
        public double FontSizeMultiplier => Math.Pow(1.1, ZoomLevel);
        public Action<double> OnZoomChanged { get; set; }
        private EditorZoomService() { }

        public void ZoomIn() { ZoomLevel = Math.Min(3, ZoomLevel + 0.5); OnZoomChanged?.Invoke(FontSizeMultiplier); }
        public void ZoomOut() { ZoomLevel = Math.Max(-3, ZoomLevel - 0.5); OnZoomChanged?.Invoke(FontSizeMultiplier); }
        public void ResetZoom() { ZoomLevel = 0; OnZoomChanged?.Invoke(FontSizeMultiplier); }
        public double ApplyZoom(double baseFontSize) => baseFontSize * FontSizeMultiplier;
    }

    // ════════════════════════════════════════════════════════════════
    //  542. Sticky Scroll — 粘性滚动
    //     参考: VS Code editor.stickyScroll
    // ════════════════════════════════════════════════════════════════

    public sealed class StickyLine
    {
        public int LineNumber { get; set; }
        public string Text { get; set; }
        public string Kind { get; set; } // namespace, class, method
        public int Indent { get; set; }
    }

    public sealed class StickyScrollProvider
    {
        private static readonly Lazy<StickyScrollProvider> _instance = new Lazy<StickyScrollProvider>(() => new StickyScrollProvider());
        public static StickyScrollProvider Instance => _instance.Value;
        private StickyScrollProvider() { }

        public List<StickyLine> GetStickyLines(string filePath, string[] lines, int scrollOffset)
        {
            var result = new List<StickyLine>();
            if (lines == null || scrollOffset < 0) return result;
            var ext = Path.GetExtension(filePath).ToLower();
            if (ext != ".cs" && ext != ".cpp" && ext != ".h") return result;

            var stack = new Stack<StickyLine>();
            for (int i = 0; i < scrollOffset && i < lines.Length; i++)
            {
                var line = lines[i];
                if (ext == ".cs")
                {
                    var ns = Regex.Match(line, @"namespace\s+([\w.]+)");
                    if (ns.Success) { stack.Push(new StickyLine { LineNumber = i, Text = line.Trim(), Kind = "namespace", Indent = 0 }); continue; }
                    var cls = Regex.Match(line, @"(class|struct|interface|enum|record)\s+(\w+)");
                    if (cls.Success) { stack.Push(new StickyLine { LineNumber = i, Text = line.Trim(), Kind = cls.Groups[1].Value, Indent = 1 }); continue; }
                    var m = Regex.Match(line, @"(public|private|protected|internal|static).*\b(\w+)\s*\(");
                    if (m.Success) { stack.Push(new StickyLine { LineNumber = i, Text = line.Trim(), Kind = "method", Indent = 2 }); continue; }
                }
                else if (ext == ".cpp" || ext == ".h")
                {
                    var cls = Regex.Match(line, @"(class|struct)\s+(\w+)");
                    if (cls.Success) { stack.Push(new StickyLine { LineNumber = i, Text = line.Trim(), Kind = cls.Groups[1].Value, Indent = 0 }); continue; }
                    var fn = Regex.Match(line, @"\b(\w+)\s+(\w+)\s*\(");
                    if (fn.Success && !line.TrimStart().StartsWith("//")) { stack.Push(new StickyLine { LineNumber = i, Text = line.Trim(), Kind = "function", Indent = 1 }); continue; }
                }
            }
            result = stack.Reverse().Take(5).ToList();
            return result;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  543. Bracket Pair Colorization — 括号对着色
    //     参考: VS Code editor.bracketPairColorization
    // ════════════════════════════════════════════════════════════════

    public sealed class BracketPair
    {
        public int OpenLine { get; set; }
        public int OpenCol { get; set; }
        public int CloseLine { get; set; }
        public int CloseCol { get; set; }
        public int Level { get; set; }
        public char OpenChar { get; set; }
        public char CloseChar { get; set; }
        public string Color => Level switch
        {
            0 => "#FFD700",
            1 => "#DA70D6",
            2 => "#87CEEB",
            3 => "#98FB98",
            _ => "#FFA07A"
        };
    }

    public sealed class BracketPairColorizer
    {
        private static readonly Lazy<BracketPairColorizer> _instance = new Lazy<BracketPairColorizer>(() => new BracketPairColorizer());
        public static BracketPairColorizer Instance => _instance.Value;
        private static readonly char[] OpenBrackets = { '(', '[', '{' };
        private static readonly char[] CloseBrackets = { ')', ']', '}' };
        private BracketPairColorizer() { }

        public List<BracketPair> FindPairs(string[] lines)
        {
            var pairs = new List<BracketPair>();
            var stack = new Stack<(int Line, int Col, char Ch)>();
            for (int i = 0; i < lines.Length; i++)
            {
                for (int j = 0; j < lines[i].Length; j++)
                {
                    char ch = lines[i][j];
                    int openIdx = Array.IndexOf(OpenBrackets, ch);
                    if (openIdx >= 0)
                    {
                        stack.Push((i, j, ch));
                    }
                    else
                    {
                        int closeIdx = Array.IndexOf(CloseBrackets, ch);
                        if (closeIdx >= 0 && stack.Count > 0)
                        {
                            var top = stack.Peek();
                            if (Array.IndexOf(OpenBrackets, top.Ch) == closeIdx)
                            {
                                stack.Pop();
                                pairs.Add(new BracketPair
                                {
                                    OpenLine = top.Line, OpenCol = top.Col,
                                    CloseLine = i, CloseCol = j,
                                    Level = stack.Count,
                                    OpenChar = top.Ch, CloseChar = ch
                                });
                            }
                        }
                    }
                }
            }
            return pairs;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  544. Context Menu Service — 右键上下文菜单
    //     参考: VS Code editor.contextMenu
    // ════════════════════════════════════════════════════════════════

    public sealed class ContextMenuItem
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Group { get; set; } = "default";
        public int Order { get; set; } = 100;
        public string When { get; set; }
        public Action Execute { get; set; }
        public Func<bool> CanExecute { get; set; } = () => true;
        public bool IsSeparator { get; set; }
    }

    public sealed class ContextMenuService
    {
        private static readonly Lazy<ContextMenuService> _instance = new Lazy<ContextMenuService>(() => new ContextMenuService());
        public static ContextMenuService Instance => _instance.Value;
        private readonly List<ContextMenuItem> _items = new List<ContextMenuItem>();
        private ContextMenuService() { LoadDefaults(); }

        private void LoadDefaults()
        {
            void Add(string id, string title, string group, int order, Action exec, string when = null) =>
                _items.Add(new ContextMenuItem { Id = id, Title = title, Group = group, Order = order, Execute = exec, When = when });
            void Sep(string group, int order) =>
                _items.Add(new ContextMenuItem { IsSeparator = true, Group = group, Order = order });

            Add("cut", "剪切", "edit", 1, () => { }, "editorHasSelection");
            Add("copy", "复制", "edit", 2, () => { }, "editorHasSelection");
            Add("paste", "粘贴", "edit", 3, () => { });
            Sep("edit", 4);
            Add("undo", "撤销", "edit", 5, () => { });
            Add("redo", "重做", "edit", 6, () => { });
            Sep("edit", 7);
            Add("find", "查找", "search", 1, () => { });
            Add("replace", "替换", "search", 2, () => { });
            Sep("search", 3);
            Add("goToDef", "转到定义", "nav", 1, () => { });
            Add("findRefs", "查找引用", "nav", 2, () => { });
            Add("rename", "重命名符号", "nav", 3, () => { });
            Sep("nav", 4);
            Add("format", "格式化文档", "action", 1, () => { });
            Add("formatSel", "格式化选中", "action", 2, () => { }, "editorHasSelection");
            Add("comment", "切换注释", "action", 3, () => { });
            Sep("action", 4);
            Add("ai.complete", "AI 补全", "ai", 1, () => { });
            Add("ai.review", "AI 审查代码", "ai", 2, () => { });
            Add("ai.explain", "AI 解释代码", "ai", 3, () => { });
            Sep("ai", 4);
            Add("cmd.run", "运行 LISP", "cmd", 1, () => { }, "resourceLangId == 'lisp'");
            Add("cmd.netload", "NETLOAD 到 CAD", "cmd", 2, () => { }, "resourceLangId == 'csharp'");
            Sep("cmd", 3);
            Add("commandPalette", "命令面板", "tools", 1, () => { });
        }

        public List<ContextMenuItem> GetItems(string context = null)
        {
            return _items.Where(i => string.IsNullOrEmpty(context) || i.Group == context || i.IsSeparator)
                         .OrderBy(i => i.Group)
                         .ThenBy(i => i.Order)
                         .ToList();
        }

        public void AddItem(ContextMenuItem item) { _items.Add(item); _items.Sort((a, b) => string.Compare(a.Group, b.Group)); }
        public void RemoveItem(string id) { _items.RemoveAll(i => i.Id == id); }

        public ContextMenu BuildContextMenu(string context = null)
        {
            var menu = new ContextMenu();
            string lastGroup = null;
            foreach (var item in GetItems(context))
            {
                if (item.IsSeparator && lastGroup != item.Group)
                {
                    menu.Items.Add(new Separator());
                    lastGroup = item.Group;
                    continue;
                }
                if (item.IsSeparator) continue;
                var menuItem = new MenuItem { Header = item.Title, Tag = item.Id, IsEnabled = item.CanExecute() };
                menuItem.Click += (s, e) => item.Execute?.Invoke();
                menu.Items.Add(menuItem);
                lastGroup = item.Group;
            }
            return menu;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  545. Tab Management — 标签页管理
    //     参考: VS Code Tab Management (dirty, preview, pin)
    // ════════════════════════════════════════════════════════════════

    public sealed class EditorTab
    {
        public string FilePath { get; set; }
        public string Label { get; set; }
        public string Title { get => Label; set => Label = value; }
        public bool IsDirty { get; set; }
        public bool IsPinned { get; set; }
        public bool IsPreview { get; set; }
        public string Language { get; set; }
        public object Editor { get; set; }
        public DateTime LastAccessed { get; set; } = DateTime.Now;
    }

    public sealed class TabManagementService
    {
        private static readonly Lazy<TabManagementService> _instance = new Lazy<TabManagementService>(() => new TabManagementService());
        public static TabManagementService Instance => _instance.Value;
        private readonly List<EditorTab> _tabs = new List<EditorTab>();
        private int _activeIndex = -1;
        public Action<List<EditorTab>, int> OnTabsChanged { get; set; }
        private TabManagementService() { }

        public List<EditorTab> GetTabs() => _tabs.ToList();
        public EditorTab ActiveTab => _activeIndex >= 0 && _activeIndex < _tabs.Count ? _tabs[_activeIndex] : null;
        public int TabCount => _tabs.Count;

        public void OpenTab(string filePath, bool asPreview = false)
        {
            var existing = _tabs.FirstOrDefault(t => t.FilePath == filePath);
            if (existing != null)
            {
                existing.LastAccessed = DateTime.Now;
                _activeIndex = _tabs.IndexOf(existing);
                OnTabsChanged?.Invoke(GetTabs(), _activeIndex);
                return;
            }
            // If preview tab exists, replace it
            if (asPreview && _tabs.Count > 0 && _tabs[_activeIndex].IsPreview)
            {
                _tabs[_activeIndex] = new EditorTab
                {
                    FilePath = filePath,
                    Label = Path.GetFileName(filePath),
                    IsPreview = true,
                    Language = DetectLanguage(filePath),
                    LastAccessed = DateTime.Now
                };
            }
            else
            {
                _tabs.Add(new EditorTab
                {
                    FilePath = filePath,
                    Label = Path.GetFileName(filePath),
                    IsPreview = asPreview,
                    Language = DetectLanguage(filePath),
                    LastAccessed = DateTime.Now
                });
                _activeIndex = _tabs.Count - 1;
            }
            OnTabsChanged?.Invoke(GetTabs(), _activeIndex);
        }

        public void CloseTab(int index)
        {
            if (index < 0 || index >= _tabs.Count) return;
            _tabs.RemoveAt(index);
            if (_activeIndex >= _tabs.Count) _activeIndex = _tabs.Count - 1;
            OnTabsChanged?.Invoke(GetTabs(), _activeIndex);
        }

        public void CloseTab(string filePath)
        {
            var idx = _tabs.FindIndex(t => t.FilePath == filePath);
            if (idx >= 0) CloseTab(idx);
        }

        public void CloseOthers(string filePath)
        {
            _tabs.RemoveAll(t => t.FilePath != filePath && !t.IsPinned);
            _activeIndex = _tabs.FindIndex(t => t.FilePath == filePath);
            OnTabsChanged?.Invoke(GetTabs(), _activeIndex);
        }

        public void CloseAll()
        {
            _tabs.Clear();
            _activeIndex = -1;
            OnTabsChanged?.Invoke(GetTabs(), _activeIndex);
        }

        public void CloseSaved()
        {
            _tabs.RemoveAll(t => !t.IsDirty && !t.IsPinned);
            OnTabsChanged?.Invoke(GetTabs(), Math.Min(_activeIndex, _tabs.Count - 1));
        }

        public void PinTab(string filePath, bool pin)
        {
            var tab = _tabs.FirstOrDefault(t => t.FilePath == filePath);
            if (tab != null) tab.IsPinned = pin;
            ReorderPinned();
            OnTabsChanged?.Invoke(GetTabs(), _activeIndex);
        }

        public void MarkDirty(string filePath, bool dirty)
        {
            var tab = _tabs.FirstOrDefault(t => t.FilePath == filePath);
            if (tab != null) tab.IsDirty = dirty;
            OnTabsChanged?.Invoke(GetTabs(), _activeIndex);
        }

        public void PromotePreview(string filePath)
        {
            var tab = _tabs.FirstOrDefault(t => t.FilePath == filePath);
            if (tab != null) tab.IsPreview = false;
        }

        public void SetActive(int index)
        {
            if (index >= 0 && index < _tabs.Count)
            {
                _activeIndex = index;
                _tabs[index].LastAccessed = DateTime.Now;
                OnTabsChanged?.Invoke(GetTabs(), _activeIndex);
            }
        }

        public void MoveTab(int fromIndex, int toIndex)
        {
            if (fromIndex < 0 || fromIndex >= _tabs.Count) return;
            if (toIndex < 0 || toIndex >= _tabs.Count) return;
            var tab = _tabs[fromIndex];
            _tabs.RemoveAt(fromIndex);
            _tabs.Insert(toIndex, tab);
            if (_activeIndex == fromIndex) _activeIndex = toIndex;
            OnTabsChanged?.Invoke(GetTabs(), _activeIndex);
        }

        private void ReorderPinned()
        {
            var pinned = _tabs.Where(t => t.IsPinned).ToList();
            var unpinned = _tabs.Where(t => !t.IsPinned).ToList();
            _tabs.Clear();
            _tabs.AddRange(pinned);
            _tabs.AddRange(unpinned);
        }

        private string DetectLanguage(string filePath)
        {
            var ext = Path.GetExtension(filePath).ToLower();
            return ext switch
            {
                ".cs" => "C#",
                ".lsp" or ".lisp" => "AutoLISP",
                ".cpp" or ".h" or ".hpp" => "C++",
                ".xaml" => "XAML",
                ".json" => "JSON",
                ".xml" => "XML",
                ".md" => "Markdown",
                ".py" => "Python",
                ".dcl" => "DCL",
                _ => "Text"
            };
        }
    }
}