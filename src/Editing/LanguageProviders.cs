using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  546. Hover Provider — 悬停提示
    //     参考: VS Code HoverProvider
    // ════════════════════════════════════════════════════════════════

    public sealed class HoverInfo
    {
        public string Content { get; set; }
        public string ContentType { get; set; } = "markdown";
        public int Line { get; set; }
        public int Column { get; set; }
        public int Length { get; set; }
        public List<MarkdownSection> Sections { get; set; } = new List<MarkdownSection>();
    }

    public sealed class MarkdownSection { public string Header { get; set; } public string Body { get; set; } }

    public sealed class HoverProvider
    {
        private static readonly Lazy<HoverProvider> _instance = new Lazy<HoverProvider>(() => new HoverProvider());
        public static HoverProvider Instance => _instance.Value;
        private readonly Dictionary<string, Func<string, string>> _hoverProviders = new Dictionary<string, Func<string, string>>();
        private HoverProvider() { LoadDefaults(); }

        private void LoadDefaults()
        {
            _hoverProviders["csharp"] = (word) => GetCSharpHover(word);
            _hoverProviders["lisp"] = (word) => GetLispHover(word);
            _hoverProviders["cpp"] = (word) => GetCppHover(word);
        }

        public HoverInfo GetHover(string filePath, string word, int line, int column)
        {
            if (string.IsNullOrEmpty(word)) return null;
            var ext = Path.GetExtension(filePath).ToLower();
            var lang = ext switch
            {
                ".cs" => "csharp",
                ".lsp" or ".lisp" => "lisp",
                ".cpp" or ".h" or ".hpp" => "cpp",
                _ => null
            };
            if (lang == null || !_hoverProviders.TryGetValue(lang, out var provider)) return null;
            var content = provider(word);
            return new HoverInfo { Content = content, Line = line, Column = column, Length = word.Length };
        }

        private string GetCSharpHover(string word)
        {
            var knownTypes = new Dictionary<string, string>
            {
                { "void", "表示方法不返回值。" },
                { "var", "隐式类型推断。编译器根据赋值表达式确定类型。" },
                { "async", "标记方法为异步方法，可配合 await 使用。" },
                { "await", "等待异步操作完成，不阻塞调用线程。" },
                { "Task", "表示一个异步操作。可使用 async/await 模式。" },
            };
            if (knownTypes.TryGetValue(word, out var info)) return "**" + word + "** — " + info;
            return "**" + word + "**";
        }

        private string GetLispHover(string word)
        {
            var knownFns = new Dictionary<string, string>
            {
                { "defun", "定义 AutoLISP 函数。格式: (defun name (args / vars) body)" },
                { "setq", "设置变量值。格式: (setq var1 val1 var2 val2 ...)" },
                { "ssget", "选择图元。格式: (ssget '((0 . \"INSERT\")))" },
                { "entget", "获取图元数据。返回图元的关联表 (dxf group codes)。" },
                { "entmod", "修改图元数据。配合 entget 使用。" },
                { "command", "执行 AutoCAD 命令。格式: (command \"LINE\" pt1 pt2 \"\")" },
                { "princ", "输出表达式到命令行，返回 nil。" },
                { "alert", "弹出消息对话框。" },
                { "vl-load-com", "加载 Visual LISP COM 扩展函数。" },
                { "vlax-get", "通过 COM 获取对象属性。" },
            };
            if (knownFns.TryGetValue(word, out var info)) return "**(" + word + ")** — " + info;
            return "**" + word + "**";
        }

        private string GetCppHover(string word)
        {
            var known = new Dictionary<string, string>
            {
                { "acrxEntryPoint", "ObjectARX 插件入口函数。AutoCAD 加载/卸载 ARX 时调用。" },
                { "acedRegCmds", "注册 AutoCAD 命令的宏。格式: acedRegCmds->addCommand(...)" },
                { "acutPrintf", "向 AutoCAD 命令行输出文本。" },
                { "acrxUnlockApplication", "解锁 ARX 应用，允许卸载。" },
            };
            if (known.TryGetValue(word, out var info)) return "**" + word + "** — " + info;
            return "**" + word + "**";
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  547. Signature Help — 函数签名帮助
    //     参考: VS Code SignatureHelpProvider
    // ════════════════════════════════════════════════════════════════

    public sealed class SignatureInfo
    {
        public string Label { get; set; }
        public string Documentation { get; set; }
        public List<SignatureParameter> Parameters { get; set; } = new List<SignatureParameter>();
        public int ActiveParameter { get; set; }
    }

    public sealed class SignatureParameter { public string Label { get; set; } public string Documentation { get; set; } }

    public sealed class SignatureHelpProvider
    {
        private static readonly Lazy<SignatureHelpProvider> _instance = new Lazy<SignatureHelpProvider>(() => new SignatureHelpProvider());
        public static SignatureHelpProvider Instance => _instance.Value;
        private readonly Dictionary<string, List<SignatureInfo>> _signatures = new Dictionary<string, List<SignatureInfo>>();
        private SignatureHelpProvider() { LoadDefaults(); }

        private void LoadDefaults()
        {
            void Add(string lang, string fn, string sig, string doc, params (string param, string pdoc)[] pars)
            {
                var info = new SignatureInfo { Label = sig, Documentation = doc };
                foreach (var p in pars) info.Parameters.Add(new SignatureParameter { Label = p.param, Documentation = p.pdoc });
                if (!_signatures.ContainsKey(lang)) _signatures[lang] = new List<SignatureInfo>();
                _signatures[lang].Add(info);
            }

            Add("lisp", "setq", "(setq symbol value ...)", "设置一个或多个变量的值", ("symbol", "变量名"), ("value", "赋的值"));
            Add("lisp", "ssget", "(ssget [sel-method] [pt1 [pt2]] [filter-list])", "选择图元并返回选择集",
                ("sel-method", "选择方式: W/C/P/F/L/ALL 等"), ("filter-list", "DXF 过滤表"));
            Add("lisp", "command", "(command [args ...])", "执行 AutoCAD 命令", ("args", "命令名及参数"));
            Add("lisp", "entget", "(entget ename)", "获取图元的关联表", ("ename", "图元名"));
            Add("lisp", "vlax-get", "(vlax-get obj prop)", "通过 COM 获取对象属性", ("obj", "COM 对象"), ("prop", "属性名"));

            Add("cpp", "acrxEntryPoint", "acrxEntryPoint(AcRx::AppMsgCode msg, void* pkt)", "ARX 插件入口",
                ("msg", "消息类型: kInitAppMsg/kUnloadAppMsg 等"), ("pkt", "应用包指针"));
            Add("cpp", "acedRegCmds", "acedRegCmds->addCommand(group, global, local, flags, cmd)", "注册命令",
                ("group", "命令组名"), ("global", "全局命令名"), ("flags", "命令标志"));
            Add("cpp", "acutPrintf", "acutPrintf(format, ...)", "向命令行输出", ("format", "格式化字符串"));

            Add("csharp", "Console.WriteLine", "Console.WriteLine(string format, params object[] args)", "输出到控制台",
                ("format", "格式化字符串"), ("args", "参数列表"));
        }

        public List<SignatureInfo> GetSignatures(string language, string functionName)
        {
            if (!_signatures.TryGetValue(language, out var sigs)) return new List<SignatureInfo>();
            return sigs.Where(s => s.Label.StartsWith("(" + functionName, StringComparison.OrdinalIgnoreCase)
                                || s.Label.StartsWith(functionName, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        public SignatureInfo GetActiveSignature(string filePath, string functionName, int paramIndex)
        {
            var ext = Path.GetExtension(filePath).ToLower();
            var lang = ext switch
            {
                ".cs" => "csharp",
                ".lsp" or ".lisp" or ".mnl" => "lisp",
                ".cpp" or ".h" or ".hpp" => "cpp",
                ".dcl" => "dcl",
                ".odcl" => "odcl",
                ".fdcl" or ".fdc" => "fdcl",
                ".grip" or ".grs" => "grip",
                _ => null
            };
            if (lang == null) return null;

            CadApiLanguage? cadLanguage = MapLanguage(lang);
            CadApiProfile profile = CadApiProfile.Current;
            var sigs = GetSignatures(lang, functionName);
            if (sigs.Count == 0)
            {
                if (cadLanguage.HasValue)
                {
                    CadApiDefinition definition = CadApiCatalog.Instance.GetSignature(cadLanguage.Value, null, functionName);
                    if (definition == null) return null;
                    return FromCadDefinition(definition, paramIndex, profile);
                }
                return null;
            }

            var sig = sigs[0];
            if (sig.Parameters.Count > 0)
            {
                sig.ActiveParameter = Math.Min(paramIndex, sig.Parameters.Count - 1);
            }
            if (cadLanguage.HasValue)
            {
                CadApiDefinition definition = CadApiCatalog.Instance.Find(cadLanguage.Value, functionName);
                if (definition != null)
                {
                    sig.Documentation = (sig.Documentation ?? string.Empty) + "  " + definition.BuildDetail(profile);
                }
            }
            return sig;
        }

        private static CadApiLanguage? MapLanguage(string language)
        {
            switch (language)
            {
                case "csharp": return CadApiLanguage.CSharp;
                case "lisp": return CadApiLanguage.AutoLisp;
                case "cpp": return CadApiLanguage.Cpp;
                case "dcl": return CadApiLanguage.Dcl;
                case "odcl": return CadApiLanguage.OpenDcl;
                case "fdcl": return CadApiLanguage.Fdcl;
                case "grip": return CadApiLanguage.Grip;
                default: return null;
            }
        }

        private static SignatureInfo FromCadDefinition(CadApiDefinition definition, int paramIndex,
            CadApiProfile profile)
        {
            var info = new SignatureInfo
            {
                Label = definition.Signature,
                Documentation = definition.BuildDetail(profile)
            };
            string signature = definition.Signature ?? string.Empty;
            int left = signature.IndexOf('(');
            int right = signature.LastIndexOf(')');
            if (left >= 0 && right > left)
            {
                string body = signature.Substring(left + 1, right - left - 1);
                foreach (string part in body.Split(','))
                {
                    string label = part.Trim();
                    if (label.Length == 0) continue;
                    info.Parameters.Add(new SignatureParameter { Label = label, Documentation = string.Empty });
                }
            }
            if (info.Parameters.Count > 0)
            {
                info.ActiveParameter = Math.Max(0, Math.Min(paramIndex, info.Parameters.Count - 1));
            }
            return info;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  548. Completion Item Provider — 补全项提供器
    //     参考: VS Code CompletionItemProvider
    // ════════════════════════════════════════════════════════════════

    public enum CompletionItemKind { Text, Method, Function, Field, Variable, Class, Interface, Module, Property, Unit, Value, Enum, Keyword, Snippet, Color, File, Reference, Folder, EnumMember, Constant, Struct, Event, Operator, TypeParameter }

    public sealed class CompletionItem
    {
        public string Label { get; set; }
        public string InsertText { get; set; }
        public string Detail { get; set; }
        public string Documentation { get; set; }
        public CompletionItemKind Kind { get; set; }
        public string SortText { get; set; }
        public string FilterText { get; set; }
        public int Preselect { get; set; }
        public List<string> CommitCharacters { get; set; }
        public string[] Tags { get; set; }
    }

    public sealed class CompletionItemProvider
    {
        private static readonly Lazy<CompletionItemProvider> _instance = new Lazy<CompletionItemProvider>(() => new CompletionItemProvider());
        public static CompletionItemProvider Instance => _instance.Value;
        private readonly Dictionary<string, List<CompletionItem>> _providers = new Dictionary<string, List<CompletionItem>>();
        private CompletionItemProvider() { LoadDefaults(); }

        private void LoadDefaults()
        {
            void Add(string lang, string label, string insert, CompletionItemKind kind, string detail = null)
            {
                if (!_providers.ContainsKey(lang)) _providers[lang] = new List<CompletionItem>();
                _providers[lang].Add(new CompletionItem { Label = label, InsertText = insert ?? label, Kind = kind, Detail = detail });
            }

            // C# keywords
            Add("csharp", "public", "public", CompletionItemKind.Keyword);
            Add("csharp", "private", "private", CompletionItemKind.Keyword);
            Add("csharp", "protected", "protected", CompletionItemKind.Keyword);
            Add("csharp", "static", "static", CompletionItemKind.Keyword);
            Add("csharp", "class", "class", CompletionItemKind.Keyword);
            Add("csharp", "void", "void", CompletionItemKind.Keyword);
            Add("csharp", "var", "var", CompletionItemKind.Keyword);
            Add("csharp", "return", "return", CompletionItemKind.Keyword);
            Add("csharp", "if", "if", CompletionItemKind.Keyword);
            Add("csharp", "foreach", "foreach", CompletionItemKind.Keyword);
            Add("csharp", "using", "using", CompletionItemKind.Keyword);
            Add("csharp", "namespace", "namespace", CompletionItemKind.Keyword);

            // LISP keywords
            Add("lisp", "defun", "defun", CompletionItemKind.Keyword, "定义函数");
            Add("lisp", "setq", "setq", CompletionItemKind.Keyword, "设置变量");
            Add("lisp", "if", "if", CompletionItemKind.Keyword);
            Add("lisp", "progn", "progn", CompletionItemKind.Keyword);
            Add("lisp", "while", "while", CompletionItemKind.Keyword);
            Add("lisp", "foreach", "foreach", CompletionItemKind.Keyword);
            Add("lisp", "ssget", "ssget", CompletionItemKind.Function, "选择集");
            Add("lisp", "entget", "entget", CompletionItemKind.Function, "获取图元数据");
            Add("lisp", "entmod", "entmod", CompletionItemKind.Function, "修改图元");
            Add("lisp", "command", "command", CompletionItemKind.Function, "执行命令");
            Add("lisp", "princ", "princ", CompletionItemKind.Function, "输出文本");
            Add("lisp", "alert", "alert", CompletionItemKind.Function, "弹出对话框");
            Add("lisp", "vl-load-com", "vl-load-com", CompletionItemKind.Function, "加载 COM");

            // C++ / ARX
            Add("cpp", "acrxEntryPoint", "acrxEntryPoint", CompletionItemKind.Function, "ARX 入口");
            Add("cpp", "acedRegCmds", "acedRegCmds", CompletionItemKind.Function, "注册命令");
            Add("cpp", "acutPrintf", "acutPrintf", CompletionItemKind.Function, "命令行输出");
            Add("cpp", "acrxUnlockApplication", "acrxUnlockApplication", CompletionItemKind.Function, "解锁应用");
            Add("cpp", "acdbOpenAcDbEntity", "acdbOpenAcDbEntity", CompletionItemKind.Function, "打开实体");
            Add("cpp", "acdbOpenObject", "acdbOpenObject", CompletionItemKind.Function, "打开对象");

            // NX Open
            Add("csharp", "Session.GetSession", "Session.GetSession()", CompletionItemKind.Method, "获取 NX 会话");
            Add("csharp", "UFSession.GetUFSession", "UFSession.GetUFSession()", CompletionItemKind.Method, "获取 UF 会话");
            Add("csharp", "UI.GetUI", "UI.GetUI()", CompletionItemKind.Method, "获取 UI 对象");
        }

        public List<CompletionItem> GetCompletions(string filePath, string prefix)
        {
            var ext = Path.GetExtension(filePath).ToLower();
            var lang = ext switch
            {
                ".cs" => "csharp",
                ".lsp" or ".lisp" => "lisp",
                ".cpp" or ".h" or ".hpp" => "cpp",
                _ => null
            };
            if (lang == null || !_providers.TryGetValue(lang, out var items)) return new List<CompletionItem>();

            if (string.IsNullOrEmpty(prefix)) return items;
            return items.Where(i => i.Label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                                 || (i.InsertText != null && i.InsertText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))).ToList();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  549. Code Action Provider — 代码操作提供器
    //     参考: VS Code CodeActionProvider (quick fix)
    // ════════════════════════════════════════════════════════════════

    public sealed class CodeAction
    {
        public string Title { get; set; }
        public string Kind { get; set; } = "quickfix";
        public string Command { get; set; }
        public Action Execute { get; set; }
        public string Diagnostic { get; set; }
        public bool IsPreferred { get; set; }
        public bool IsDisabled { get; set; }
        public string DisabledReason { get; set; }
    }

    public sealed class CodeActionProvider
    {
        private static readonly Lazy<CodeActionProvider> _instance = new Lazy<CodeActionProvider>(() => new CodeActionProvider());
        public static CodeActionProvider Instance => _instance.Value;
        private CodeActionProvider() { }

        public List<CodeAction> GetActions(string filePath, string[] lines, int startLine, int endLine, string diagnostic = null)
        {
            var actions = new List<CodeAction>();
            if (lines == null) return actions;

            // 添加缺失的 using
            if (diagnostic != null && diagnostic.Contains("找不到"))
            {
                actions.Add(new CodeAction { Title = "添加缺失的 using", Kind = "quickfix", IsPreferred = true });
            }

            // LISP 特定
            var ext = Path.GetExtension(filePath).ToLower();
            if (ext == ".lsp" || ext == ".lisp")
            {
                for (int i = startLine; i <= endLine && i < lines.Length; i++)
                {
                    if (lines[i].Contains("(defun") && !lines[i].Contains("c:"))
                        actions.Add(new CodeAction { Title = "注册为命令 (c: 前缀)", Kind = "refactor" });
                    if (lines[i].Contains("(setq ") && lines[i].Contains("\""))
                        actions.Add(new CodeAction { Title = "提取为常量", Kind = "refactor.extract" });
                    if (lines[i].TrimStart().StartsWith(";;"))
                        actions.Add(new CodeAction { Title = "转换单行注释为多行", Kind = "refactor" });
                }
            }

            // C# 特定
            if (ext == ".cs")
            {
                for (int i = startLine; i <= endLine && i < lines.Length; i++)
                {
                    if (lines[i].Contains("var "))
                        actions.Add(new CodeAction { Title = "转换为显式类型", Kind = "refactor" });
                    if (lines[i].Contains("foreach") && lines[i].Contains("var "))
                        actions.Add(new CodeAction { Title = "转换为 for 循环", Kind = "refactor.rewrite" });
                    if (Regex.IsMatch(lines[i], @"if\s*\(\s*\w+\s*==\s*\w+\s*\)"))
                        actions.Add(new CodeAction { Title = "转换为 switch 语句", Kind = "refactor.rewrite" });
                }
            }

            actions.Add(new CodeAction { Title = "格式化文档", Kind = "source.fixAll" });
            actions.Add(new CodeAction { Title = "整理 using 语句", Kind = "source.organizeImports" });
            actions.Add(new CodeAction { Title = "AI 解释此代码", Kind = "source.ai" });

            return actions;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  550. Format Provider — 格式化提供器
    //     参考: VS Code DocumentFormattingEditProvider
    // ════════════════════════════════════════════════════════════════

    public sealed class FormatOptions
    {
        public int TabSize { get; set; } = 4;
        public bool InsertSpaces { get; set; } = true;
        public bool FormatOnSave { get; set; } = false;
        public bool FormatOnType { get; set; } = false;
        public bool FormatOnPaste { get; set; } = false;
        public int WrapColumn { get; set; } = 80;
        public bool TrimTrailingWhitespace { get; set; } = true;
        public bool InsertFinalNewline { get; set; } = true;
    }

    public sealed class FormatProvider
    {
        private static readonly Lazy<FormatProvider> _instance = new Lazy<FormatProvider>(() => new FormatProvider());
        public static FormatProvider Instance => _instance.Value;
        public FormatOptions Options { get; set; } = new FormatOptions();
        private FormatProvider() { }

        public string Format(string filePath, string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var ext = Path.GetExtension(filePath).ToLower();
            return ext switch
            {
                ".cs" => FormatCSharp(text),
                ".lsp" or ".lisp" => FormatLisp(text),
                ".cpp" or ".h" or ".hpp" => FormatCpp(text),
                ".json" => FormatJson(text),
                _ => text
            };
        }

        private string FormatCSharp(string text)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n');
            var result = new List<string>();
            int indent = 0;
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("}")) indent = Math.Max(0, indent - 1);
                var indentStr = new string(Options.InsertSpaces ? ' ' : '\t', Options.InsertSpaces ? indent * Options.TabSize : indent);
                result.Add(string.IsNullOrEmpty(trimmed) ? "" : indentStr + trimmed);
                foreach (char c in trimmed)
                {
                    if (c == '{') indent++;
                    else if (c == '}') indent = Math.Max(0, indent - 1);
                }
            }
            var formatted = string.Join("\n", result);
            if (Options.TrimTrailingWhitespace)
                formatted = Regex.Replace(formatted, @"[ \t]+$", "", RegexOptions.Multiline);
            if (Options.InsertFinalNewline && !formatted.EndsWith("\n"))
                formatted += "\n";
            return formatted;
        }

        private string FormatLisp(string text)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n');
            var result = new List<string>();
            int indent = 0;
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith(";;")) { result.Add(trimmed); continue; }
                var openParens = trimmed.Count(c => c == '(');
                var closeParens = trimmed.Count(c => c == ')');
                if (openParens < closeParens && indent > 0) indent = Math.Max(0, indent - 1);
                result.Add(string.IsNullOrEmpty(trimmed) ? "" : new string(' ', indent * 2) + trimmed);
                if (openParens > closeParens) indent++;
                else if (openParens < closeParens) indent = Math.Max(0, indent - 1);
            }
            return string.Join("\n", result);
        }

        private string FormatCpp(string text) { return FormatCSharp(text); }

        private string FormatJson(string text)
        {
            try { return JsonSerializer.Serialize(JsonDocument.Parse(text), new JsonSerializerOptions { WriteIndented = true }); }
            catch { return text; }
        }

        public string FormatRange(string filePath, string text, int startLine, int endLine)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n');
            if (startLine < 0 || endLine >= lines.Length) return text;
            var range = string.Join("\n", lines.Skip(startLine).Take(endLine - startLine + 1));
            var formattedRange = Format(filePath, range);
            var formattedLines = formattedRange.Split('\n');
            for (int i = 0; i < formattedLines.Length && startLine + i <= endLine; i++)
                lines[startLine + i] = formattedLines[i];
            return string.Join("\n", lines);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  551. Folding Range Provider — 折叠区域提供器
    //     参考: VS Code FoldingRangeProvider
    // ════════════════════════════════════════════════════════════════

    public sealed class FoldingRange
    {
        public int Start { get; set; }
        public int End { get; set; }
        public string Kind { get; set; } = "region";
        public string Detail { get; set; }
    }

    public sealed class FoldingRangeProvider
    {
        private static readonly Lazy<FoldingRangeProvider> _instance = new Lazy<FoldingRangeProvider>(() => new FoldingRangeProvider());
        public static FoldingRangeProvider Instance => _instance.Value;
        private FoldingRangeProvider() { }

        public List<FoldingRange> GetFoldingRanges(string filePath, string[] lines)
        {
            var ranges = new List<FoldingRange>();
            if (lines == null) return ranges;
            var ext = Path.GetExtension(filePath).ToLower();

            if (ext == ".cs" || ext == ".cpp" || ext == ".h")
            {
                var stack = new Stack<(int Line, string Detail)>();
                for (int i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    if (line.Contains("{")) { stack.Push((i, line.Trim())); }
                    if (line.Contains("}"))
                    {
                        if (stack.Count > 0)
                        {
                            var (start, detail) = stack.Pop();
                            if (i > start + 1)
                                ranges.Add(new FoldingRange { Start = start, End = i, Detail = detail });
                        }
                    }
                    // 注释折叠
                    if (line.TrimStart().StartsWith("///") || line.TrimStart().StartsWith("//"))
                    {
                        int start = i;
                        while (i + 1 < lines.Length && (lines[i + 1].TrimStart().StartsWith("///") || lines[i + 1].TrimStart().StartsWith("//"))) i++;
                        if (i > start + 1) ranges.Add(new FoldingRange { Start = start, End = i, Kind = "comment" });
                    }
                }
            }
            else if (ext == ".lsp" || ext == ".lisp")
            {
                var stack = new Stack<(int Line, string Detail)>();
                for (int i = 0; i < lines.Length; i++)
                {
                    int opens = lines[i].Count(c => c == '(');
                    int closes = lines[i].Count(c => c == ')');
                    if (opens > closes) stack.Push((i, lines[i].Trim()));
                    if (closes > opens && stack.Count > 0)
                    {
                        var (start, detail) = stack.Pop();
                        if (i > start + 1) ranges.Add(new FoldingRange { Start = start, End = i, Detail = detail });
                    }
                }
            }
            return ranges;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  552. Selection Range Provider — 选择范围提供器
    //     参考: VS Code SelectionRangeProvider
    // ════════════════════════════════════════════════════════════════

    public sealed class SelectionRange
    {
        public int StartLine { get; set; }
        public int StartColumn { get; set; }
        public int EndLine { get; set; }
        public int EndColumn { get; set; }
        public SelectionRange Parent { get; set; }
    }

    public sealed class SelectionRangeProvider
    {
        private static readonly Lazy<SelectionRangeProvider> _instance = new Lazy<SelectionRangeProvider>(() => new SelectionRangeProvider());
        public static SelectionRangeProvider Instance => _instance.Value;
        private SelectionRangeProvider() { }

        public SelectionRange GetSelectionRange(string filePath, string[] lines, int line, int column)
        {
            if (lines == null || line < 0 || line >= lines.Length) return null;
            var ext = Path.GetExtension(filePath).ToLower();

            var current = new SelectionRange { StartLine = line, StartColumn = 0, EndLine = line, EndColumn = lines[line].Length };
            SelectionRange deepest = current;

            if (ext == ".cs" || ext == ".cpp")
            {
                // 找包围的大括号
                var stack = new Stack<(int Line, int Col)>();
                for (int i = 0; i <= line; i++)
                {
                    for (int j = 0; j < lines[i].Length; j++)
                    {
                        if (lines[i][j] == '{') stack.Push((i, j));
                        if (lines[i][j] == '}' && stack.Count > 0)
                        {
                            var (sl, sc) = stack.Pop();
                            if (sl <= line && i >= line)
                            {
                                deepest = new SelectionRange { StartLine = sl, StartColumn = sc, EndLine = i, EndColumn = j, Parent = deepest };
                            }
                        }
                    }
                }
            }
            else if (ext == ".lsp" || ext == ".lisp")
            {
                var stack = new Stack<(int Line, int Col)>();
                for (int i = 0; i <= line; i++)
                {
                    for (int j = 0; j < lines[i].Length; j++)
                    {
                        if (lines[i][j] == '(') stack.Push((i, j));
                        if (lines[i][j] == ')' && stack.Count > 0)
                        {
                            var (sl, sc) = stack.Pop();
                            if (sl <= line && i >= line)
                            {
                                deepest = new SelectionRange { StartLine = sl, StartColumn = sc, EndLine = i, EndColumn = j, Parent = deepest };
                            }
                        }
                    }
                }
            }
            return deepest;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  553. Document Link Provider — 文档链接提供器
    //     参考: VS Code DocumentLinkProvider
    // ════════════════════════════════════════════════════════════════

    public sealed class DocumentLink
    {
        public int Line { get; set; }
        public int StartColumn { get; set; }
        public int EndColumn { get; set; }
        public string Url { get; set; }
        public string Tooltip { get; set; }
    }

    public sealed class DocumentLinkProvider
    {
        private static readonly Lazy<DocumentLinkProvider> _instance = new Lazy<DocumentLinkProvider>(() => new DocumentLinkProvider());
        public static DocumentLinkProvider Instance => _instance.Value;
        private DocumentLinkProvider() { }

        public List<DocumentLink> GetLinks(string filePath, string[] lines)
        {
            var links = new List<DocumentLink>();
            if (lines == null) return links;

            for (int i = 0; i < lines.Length; i++)
            {
                // HTTP/HTTPS 链接
                foreach (Match m in Regex.Matches(lines[i], @"https?://[^\s)""']+"))
                    links.Add(new DocumentLink { Line = i, StartColumn = m.Index, EndColumn = m.Index + m.Length, Url = m.Value, Tooltip = m.Value });

                // using 引用
                var usingMatch = Regex.Match(lines[i], @"using\s+([\w.]+);");
                if (usingMatch.Success)
                    links.Add(new DocumentLink { Line = i, StartColumn = usingMatch.Groups[1].Index, EndColumn = usingMatch.Groups[1].Index + usingMatch.Groups[1].Length, Url = "csharp://namespace/" + usingMatch.Groups[1].Value, Tooltip = "转到 " + usingMatch.Groups[1].Value });

                // include 引用
                var incMatch = Regex.Match(lines[i], @"#include\s+[<\""]([^>\""]+)[>\""]");
                if (incMatch.Success)
                    links.Add(new DocumentLink { Line = i, StartColumn = incMatch.Groups[1].Index, EndColumn = incMatch.Groups[1].Index + incMatch.Groups[1].Length, Url = "cpp://include/" + incMatch.Groups[1].Value, Tooltip = "打开 " + incMatch.Groups[1].Value });

                // LISP load
                var loadMatch = Regex.Match(lines[i], @"\(load\s+\""([^\""]+)\""");
                if (loadMatch.Success)
                    links.Add(new DocumentLink { Line = i, StartColumn = loadMatch.Groups[1].Index, EndColumn = loadMatch.Groups[1].Index + loadMatch.Groups[1].Length, Url = "lisp://load/" + loadMatch.Groups[1].Value, Tooltip = "加载 " + loadMatch.Groups[1].Value });
            }
            return links;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  554. Color Provider — 颜色提供器
    //     参考: VS Code DocumentColorProvider
    // ════════════════════════════════════════════════════════════════

    public sealed class ColorInfo
    {
        public int Line { get; set; }
        public int StartColumn { get; set; }
        public int EndColumn { get; set; }
        public byte R { get; set; }
        public byte G { get; set; }
        public byte B { get; set; }
        public byte A { get; set; } = 255;
        public string Format { get; set; }

        public string Hex => "#" + A.ToString("X2") + R.ToString("X2") + G.ToString("X2") + B.ToString("X2");
    }

    public sealed class ColorProvider
    {
        private static readonly Lazy<ColorProvider> _instance = new Lazy<ColorProvider>(() => new ColorProvider());
        public static ColorProvider Instance => _instance.Value;
        private ColorProvider() { }

        public List<ColorInfo> GetColors(string[] lines)
        {
            var colors = new List<ColorInfo>();
            if (lines == null) return colors;

            for (int i = 0; i < lines.Length; i++)
            {
                // #RGB / #RRGGBB / #AARRGGBB
                foreach (Match m in Regex.Matches(lines[i], @"#([0-9A-Fa-f]{3,8})\b"))
                {
                    var hex = m.Groups[1].Value;
                    var color = ParseHexColor(hex);
                    if (color != null)
                    {
                        color.Line = i;
                        color.StartColumn = m.Index;
                        color.EndColumn = m.Index + m.Length;
                        color.Format = "#" + hex;
                        colors.Add(color);
                    }
                }
                // Color.FromRgb(r, g, b)
                foreach (Match m in Regex.Matches(lines[i], @"Color\.FromRgb\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)"))
                {
                    colors.Add(new ColorInfo
                    {
                        Line = i, StartColumn = m.Index, EndColumn = m.Index + m.Length,
                        R = byte.Parse(m.Groups[1].Value), G = byte.Parse(m.Groups[2].Value), B = byte.Parse(m.Groups[3].Value),
                        Format = "Color.FromRgb"
                    });
                }
            }
            return colors;
        }

        private ColorInfo ParseHexColor(string hex)
        {
            try
            {
                var c = new ColorInfo();
                if (hex.Length == 3) { c.R = Convert.ToByte(hex.Substring(0, 1) + hex.Substring(0, 1), 16); c.G = Convert.ToByte(hex.Substring(1, 1) + hex.Substring(1, 1), 16); c.B = Convert.ToByte(hex.Substring(2, 1) + hex.Substring(2, 1), 16); }
                else if (hex.Length == 6) { c.R = Convert.ToByte(hex.Substring(0, 2), 16); c.G = Convert.ToByte(hex.Substring(2, 2), 16); c.B = Convert.ToByte(hex.Substring(4, 2), 16); }
                else if (hex.Length == 8) { c.A = Convert.ToByte(hex.Substring(0, 2), 16); c.R = Convert.ToByte(hex.Substring(2, 2), 16); c.G = Convert.ToByte(hex.Substring(4, 2), 16); c.B = Convert.ToByte(hex.Substring(6, 2), 16); }
                else return null;
                return c;
            }
            catch { return null; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  555. Rename Provider — 重命名提供器
    //     参考: VS Code RenameProvider
    // ════════════════════════════════════════════════════════════════

    public sealed class RenameEdit
    {
        public string FilePath { get; set; }
        public int Line { get; set; }
        public int StartColumn { get; set; }
        public int EndColumn { get; set; }
        public string OldText { get; set; }
        public string NewText { get; set; }
    }

    public sealed class RenameProvider
    {
        private static readonly Lazy<RenameProvider> _instance = new Lazy<RenameProvider>(() => new RenameProvider());
        public static RenameProvider Instance => _instance.Value;
        private RenameProvider() { }

        public List<RenameEdit> FindAllReferences(string rootDir, string filePath, string symbolName, int line, int column)
        {
            var edits = new List<RenameEdit>();
            if (string.IsNullOrEmpty(symbolName)) return edits;
            var ext = Path.GetExtension(filePath).ToLower();
            var extensions = new[] { ext };
            if (ext == ".cs") extensions = new[] { ".cs" };
            else if (ext == ".lsp" || ext == ".lisp") extensions = new[] { ".lsp", ".lisp" };
            else if (ext == ".cpp" || ext == ".h") extensions = new[] { ".cpp", ".h", ".hpp" };

            foreach (var searchExt in extensions)
            {
                try
                {
                    foreach (var file in Directory.EnumerateFiles(rootDir, "*" + searchExt, SearchOption.AllDirectories))
                    {
                        if (file.Split(Path.DirectorySeparatorChar).Any(p => p == "bin" || p == "obj")) continue;
                        try
                        {
                            var lines = File.ReadAllLines(file);
                            for (int i = 0; i < lines.Length; i++)
                            {
                                foreach (Match m in Regex.Matches(lines[i], @"\b" + Regex.Escape(symbolName) + @"\b"))
                                {
                                    edits.Add(new RenameEdit { FilePath = file, Line = i, StartColumn = m.Index, EndColumn = m.Index + m.Length, OldText = symbolName });
                                }
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
            return edits;
        }

        public List<RenameEdit> PrepareRename(string rootDir, string filePath, string symbolName, string newName, int line, int column)
        {
            var edits = FindAllReferences(rootDir, filePath, symbolName, line, column);
            foreach (var edit in edits) edit.NewText = newName;
            return edits;
        }

        public void ApplyRenames(List<RenameEdit> edits)
        {
            var byFile = edits.GroupBy(e => e.FilePath);
            foreach (var group in byFile)
            {
                try
                {
                    var lines = File.ReadAllLines(group.Key);
                    foreach (var edit in group.OrderByDescending(e => e.StartColumn))
                    {
                        if (edit.Line < 0 || edit.Line >= lines.Length) continue;
                        lines[edit.Line] = lines[edit.Line].Substring(0, edit.StartColumn) + edit.NewText + lines[edit.Line][edit.EndColumn..];
                    }
                    File.WriteAllLines(group.Key, lines);
                }
                catch { }
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  556-560: Workspace Edit / FileSystem / Search Providers
    // ════════════════════════════════════════════════════════════════

    public sealed class WorkspaceEdit
    {
        public Dictionary<string, List<TextEdit>> Edits { get; set; } = new Dictionary<string, List<TextEdit>>();
        public List<FileCreateEdit> Creates { get; set; } = new List<FileCreateEdit>();
        public List<string> Deletes { get; set; } = new List<string>();
        public List<FileRenameEdit> Renames { get; set; } = new List<FileRenameEdit>();
    }

    public sealed class TextEdit { public int Line { get; set; } public int StartColumn { get; set; } public int EndColumn { get; set; } public string NewText { get; set; } }
    public sealed class FileCreateEdit { public string FilePath { get; set; } public string Content { get; set; } }
    public sealed class FileRenameEdit { public string OldPath { get; set; } public string NewPath { get; set; } }

    public sealed class FileSystemWatcherService
    {
        private static readonly Lazy<FileSystemWatcherService> _instance = new Lazy<FileSystemWatcherService>(() => new FileSystemWatcherService());
        public static FileSystemWatcherService Instance => _instance.Value;
        private readonly Dictionary<string, FileSystemWatcher> _watchers = new Dictionary<string, FileSystemWatcher>();
        public Action<string, WatcherChangeTypes> OnFileChanged { get; set; }
        private FileSystemWatcherService() { }

        public void Watch(string dir, string filter = "*.*")
        {
            if (_watchers.ContainsKey(dir + filter)) return;
            try
            {
                var w = new FileSystemWatcher(dir, filter)
                {
                    IncludeSubdirectories = true,
                    EnableRaisingEvents = true
                };
                w.Changed += (s, e) => OnFileChanged?.Invoke(e.FullPath, WatcherChangeTypes.Changed);
                w.Created += (s, e) => OnFileChanged?.Invoke(e.FullPath, WatcherChangeTypes.Created);
                w.Deleted += (s, e) => OnFileChanged?.Invoke(e.FullPath, WatcherChangeTypes.Deleted);
                w.Renamed += (s, e) => { OnFileChanged?.Invoke(e.OldFullPath, WatcherChangeTypes.Renamed); OnFileChanged?.Invoke(e.FullPath, WatcherChangeTypes.Created); };
                _watchers[dir + filter] = w;
            }
            catch { }
        }

        public void StopWatch(string dir, string filter = "*.*")
        {
            var key = dir + filter;
            if (_watchers.TryGetValue(key, out var w))
            {
                w.EnableRaisingEvents = false;
                w.Dispose();
                _watchers.Remove(key);
            }
        }

        public void StopAll()
        {
            foreach (var w in _watchers.Values) { w.EnableRaisingEvents = false; w.Dispose(); }
            _watchers.Clear();
        }
    }

    public enum WatcherChangeTypes { Created, Changed, Deleted, Renamed }

    public sealed class FileSearchService
    {
        private static readonly Lazy<FileSearchService> _instance = new Lazy<FileSearchService>(() => new FileSearchService());
        public static FileSearchService Instance => _instance.Value;
        private FileSearchService() { }

        public List<string> Search(string rootDir, string pattern, int maxResults = 200)
        {
            var results = new List<string>();
            try
            {
                foreach (var f in Directory.EnumerateFiles(rootDir, "*.*", SearchOption.AllDirectories))
                {
                    var parts = f.Split(Path.DirectorySeparatorChar);
                    if (parts.Any(p => p == "bin" || p == "obj" || p == ".git")) continue;
                    var fileName = Path.GetFileName(f);
                    if (fileName.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        results.Add(f);
                        if (results.Count >= maxResults) break;
                    }
                }
            }
            catch { }
            return results;
        }

        public List<string> SearchGlob(string rootDir, string globPattern, int maxResults = 200)
        {
            var results = new List<string>();
            var regex = GlobToRegex(globPattern);
            try
            {
                foreach (var f in Directory.EnumerateFiles(rootDir, "*.*", SearchOption.AllDirectories))
                {
                    var parts = f.Split(Path.DirectorySeparatorChar);
                    if (parts.Any(p => p == "bin" || p == "obj" || p == ".git")) continue;
                    if (regex.IsMatch(Path.GetFileName(f)))
                    {
                        results.Add(f);
                        if (results.Count >= maxResults) break;
                    }
                }
            }
            catch { }
            return results;
        }

        private Regex GlobToRegex(string glob)
        {
            var sb = new StringBuilder();
            sb.Append('^');
            foreach (char c in glob)
            {
                if (c == '*') sb.Append(".*");
                else if (c == '?') sb.Append('.');
                else if ("\\+()|^$.{}[]".Contains(c)) sb.Append('\\').Append(c);
                else sb.Append(c);
            }
            sb.Append('$');
            return new Regex(sb.ToString(), RegexOptions.IgnoreCase);
        }
    }

    public sealed class DocumentFilter
    {
        public string Scheme { get; set; } = "file";
        public string Language { get; set; }
        public string Pattern { get; set; }
        public bool Matches(string filePath)
        {
            if (!string.IsNullOrEmpty(Pattern))
            {
                var regex = new Regex(Pattern.Replace("*", ".*").Replace("?", "."));
                return regex.IsMatch(filePath);
            }
            return true;
        }
    }
}
