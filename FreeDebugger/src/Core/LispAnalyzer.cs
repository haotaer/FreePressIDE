using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FreePress.LispDebugger.Core
{
    public sealed class LispFunctionDefinition
    {
        public string Name { get; set; }
        public string FilePath { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public int EndLine { get; set; }
        public bool IsCommand { get; set; }
        public List<string> Parameters { get; private set; }
        public List<string> Locals { get; private set; }
        public string Signature { get; set; }

        /// <summary>
        /// 同名函数在多个被索引文件中重复定义（外部定义不明确）时为 true。
        /// 此时不校验调用参数个数，避免把不同文件里的签名混在一起误报。
        /// </summary>
        public bool IsAmbiguous { get; set; }

        public LispFunctionDefinition()
        {
            Name = string.Empty;
            FilePath = string.Empty;
            Signature = string.Empty;
            Parameters = new List<string>();
            Locals = new List<string>();
            Line = 1;
            Column = 1;
            EndLine = 1;
        }

        public override string ToString()
        {
            return (IsCommand ? "命令 " : "函数 ") + Name;
        }
    }

    public sealed class LispAnalysisResult
    {
        public LispParseResult Parse { get; set; }
        public List<LispDiagnostic> Diagnostics { get; private set; }
        public List<LispFunctionDefinition> Functions { get; private set; }
        public HashSet<string> Variables { get; private set; }
        public HashSet<string> UnknownFunctions { get; private set; }
        public int LineCount { get; set; }

        public LispAnalysisResult()
        {
            Diagnostics = new List<LispDiagnostic>();
            Functions = new List<LispFunctionDefinition>();
            Variables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            UnknownFunctions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        public int ErrorCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Diagnostics.Count; i++)
                {
                    if (Diagnostics[i].Severity == DiagnosticSeverity.Error) n++;
                }
                return n;
            }
        }

        public int WarningCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Diagnostics.Count; i++)
                {
                    if (Diagnostics[i].Severity == DiagnosticSeverity.Warning) n++;
                }
                return n;
            }
        }

        public string Summary
        {
            get
            {
                if (Diagnostics.Count == 0)
                {
                    return string.Format(CultureInfo.InvariantCulture,
                        "检查通过：{0} 个函数，未发现问题。", Functions.Count);
                }

                return string.Format(CultureInfo.InvariantCulture,
                    "{0} 个错误，{1} 个警告，{2} 个函数。", ErrorCount, WarningCount, Functions.Count);
            }
        }
    }

    /// <summary>
    /// 在语法树之上做符号分析：收集用户函数、参数/局部变量、全局变量，
    /// 并检查未知函数、内置函数参数个数、用户函数调用参数个数。
    /// </summary>
    public static class LispAnalyzer
    {
        private static readonly HashSet<string> SpecialForms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "defun", "defun-q", "lambda", "progn", "quote", "function", "setq", "if", "cond",
            "while", "repeat", "foreach", "and", "or", "not", "command", "command-s", "vl-cmdf"
        };

        public static LispAnalysisResult Analyze(string text, IEnumerable<LispFunctionDefinition> externalDefinitions, bool checkUnknownFunctions)
        {
            LispAnalysisResult result = new LispAnalysisResult();
            LispParseResult parse = LispParser.Parse(text);
            result.Parse = parse;
            result.LineCount = parse.LineCount;

            LispCheckResult syntax = LispSyntaxChecker.Check(text);
            result.Diagnostics.AddRange(syntax.Diagnostics);

            Dictionary<string, LispFunctionDefinition> localFunctions =
                new Dictionary<string, LispFunctionDefinition>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, LispFunctionDefinition> externalFunctions =
                new Dictionary<string, LispFunctionDefinition>(StringComparer.OrdinalIgnoreCase);
            if (externalDefinitions != null)
            {
                foreach (LispFunctionDefinition definition in externalDefinitions)
                {
                    if (definition == null || string.IsNullOrEmpty(definition.Name))
                    {
                        continue;
                    }

                    LispFunctionDefinition existing;
                    if (externalFunctions.TryGetValue(definition.Name, out existing))
                    {
                        // 同名多个外部定义时签名不明确：标记为不明确，但保留首个签名，
                        // 不要清空参数——否则会误报“该函数没有参数却传入了 N 个”。
                        existing.IsAmbiguous = true;
                        externalFunctions[definition.Name] = existing;
                        continue;
                    }
                    externalFunctions[definition.Name] = definition;
                }
            }

            Collector collector = new Collector(localFunctions, result.Variables);
            for (int i = 0; i < parse.TopLevel.Count; i++)
            {
                collector.Collect(parse.TopLevel[i]);
            }

            for (int i = 0; i < parse.TopLevel.Count; i++)
            {
                collector.Verify(parse.TopLevel[i], result, externalFunctions, checkUnknownFunctions, 0);
            }

            foreach (LispFunctionDefinition definition in localFunctions.Values)
            {
                result.Functions.Add(definition);
            }

            result.Functions.Sort(delegate(LispFunctionDefinition a, LispFunctionDefinition b)
            {
                return a.Line.CompareTo(b.Line);
            });

            result.Diagnostics.Sort(delegate(LispDiagnostic a, LispDiagnostic b)
            {
                int c = a.Line.CompareTo(b.Line);
                if (c != 0) return c;
                c = a.Column.CompareTo(b.Column);
                if (c != 0) return c;
                return a.Severity.CompareTo(b.Severity);
            });

            return result;
        }

        public static IList<LispCompletionItem> BuildCompletionItems(
            string text,
            string prefix,
            int limit,
            LispFunctionDatabase database,
            IEnumerable<LispFunctionDefinition> userFunctions,
            LispParseResult parse)
        {
            List<LispCompletionItem> items = new List<LispCompletionItem>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string normalized = (prefix ?? string.Empty).ToLowerInvariant();

            if (database != null)
            {
                items.AddRange(database.GetCompletionItems(normalized, limit));
                for (int i = 0; i < items.Count; i++)
                {
                    seen.Add(items[i].Text);
                }
            }

            AddSymbols(items, seen, GetFunctionNames(userFunctions), normalized, limit, LispCompletionKind.Function);
            AddSymbols(items, seen, CollectKnownVariables(text, parse), normalized, limit, LispCompletionKind.Variable);
            AddKeyword(items, seen, "t", normalized);
            AddKeyword(items, seen, "nil", normalized);
            AddKeyword(items, seen, "pi", normalized);

            // 代码片段骨架（Snippet）：独立于 seen，可与同名内置函数共存，
            // 由用户在前缀输入时按需挑选，插入整段模板。
            AddSnippets(items, normalized);

            return items;
        }

        private static void AddSnippets(List<LispCompletionItem> items, string prefix)
        {
            IList<LispCompletionItem> snippets = LispSnippetProvider.GetSnippets(prefix);
            for (int i = 0; i < snippets.Count; i++)
            {
                items.Add(snippets[i]);
            }
        }

        private static IEnumerable<string> GetFunctionNames(IEnumerable<LispFunctionDefinition> definitions)
        {
            if (definitions == null)
            {
                yield break;
            }

            foreach (LispFunctionDefinition definition in definitions)
            {
                if (definition != null && !string.IsNullOrEmpty(definition.Name))
                {
                    yield return definition.Name;
                }
            }
        }

        private static void AddSymbols(List<LispCompletionItem> items, HashSet<string> seen,
            IEnumerable<string> names, string prefix, int limit, LispCompletionKind kind)
        {
            List<string> sorted = new List<string>();
            foreach (string name in names)
            {
                if (name == null || name.Length == 0 || seen.Contains(name))
                {
                    continue;
                }
                if (prefix.Length > 0 && !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                sorted.Add(name);
            }

            sorted.Sort(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < sorted.Count; i++)
            {
                if (limit > 0 && items.Count >= limit)
                {
                    return;
                }
                seen.Add(sorted[i]);
                items.Add(new LispCompletionItem(sorted[i], kind, kind == LispCompletionKind.Variable ? "变量" : "用户函数"));
            }
        }

        private static void AddKeyword(List<LispCompletionItem> items, HashSet<string> seen, string name, string prefix)
        {
            if (seen.Contains(name))
            {
                return;
            }
            if (prefix.Length > 0 && !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            seen.Add(name);
            items.Add(new LispCompletionItem(name, LispCompletionKind.Keyword, "AutoLISP 常量"));
        }

        private static IEnumerable<string> CollectKnownVariables(string text, LispParseResult parse)
        {
            HashSet<string> variables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < parse.TopLevel.Count; i++)
            {
                Collector collector = new Collector(null, variables);
                collector.Collect(parse.TopLevel[i]);
            }
            return variables;
        }

        private sealed class Collector
        {
            private readonly Dictionary<string, LispFunctionDefinition> _functions;
            private readonly HashSet<string> _variables;

            public Collector(Dictionary<string, LispFunctionDefinition> functions, HashSet<string> variables)
            {
                _functions = functions;
                _variables = variables;
            }

            public void Collect(LispNode node)
            {
                if (node == null)
                {
                    return;
                }

                // 被引用的数据不需要收集定义。
                if (node.Quoted)
                {
                    return;
                }

                if (node.IsList)
                {
                    string head = node.Head;
                    if (string.Equals(head, "defun", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(head, "defun-q", StringComparison.OrdinalIgnoreCase))
                    {
                        CollectDefun(node);
                        return;
                    }

                    if (string.Equals(head, "lambda", StringComparison.OrdinalIgnoreCase))
                    {
                        if (node.Children.Count >= 2)
                        {
                            CollectParameterList(node.Children[1], null, true);
                        }
                    }
                    else if (string.Equals(head, "setq", StringComparison.OrdinalIgnoreCase))
                    {
                        for (int i = 1; i + 1 < node.Children.Count; i += 2)
                        {
                            LispNode variable = node.Children[i];
                            if (variable.IsAtom && !variable.Quoted)
                            {
                                _variables.Add(variable.Atom);
                            }
                            Collect(node.Children[i + 1]);
                        }
                        return;
                    }

                    for (int i = 0; i < node.Children.Count; i++)
                    {
                        Collect(node.Children[i]);
                    }
                }
                else if (node.IsAtom && !node.Quoted)
                {
                    // 单独出现的符号不一定是变量；只有 setq/参数表会记录。
                }
            }

            private void CollectDefun(LispNode node)
            {
                if (node.Children.Count < 3)
                {
                    return;
                }

                LispNode nameNode = node.Children[1];
                string name = nameNode.IsAtom ? nameNode.Atom : string.Empty;
                LispNode argsNode = node.Children[2];

                LispFunctionDefinition definition = new LispFunctionDefinition
                {
                    Name = name,
                    Line = node.Line,
                    Column = node.Column,
                    EndLine = node.EndLine,
                    IsCommand = name != null && name.StartsWith("c:", StringComparison.OrdinalIgnoreCase),
                    Signature = BuildSignature(name, argsNode)
                };

                CollectParameterList(argsNode, definition, false);

                if (_functions != null && name.Length > 0)
                {
                    if (!_functions.ContainsKey(name))
                    {
                        _functions[name] = definition;
                    }
                }

                for (int i = 3; i < node.Children.Count; i++)
                {
                    Collect(node.Children[i]);
                }
            }

            private void CollectParameterList(LispNode argsNode, LispFunctionDefinition definition, bool lambda)
            {
                if (argsNode == null || !argsNode.IsList)
                {
                    return;
                }

                bool afterSlash = false;
                for (int i = 0; i < argsNode.Children.Count; i++)
                {
                    LispNode child = argsNode.Children[i];
                    if (!child.IsAtom)
                    {
                        continue;
                    }

                    if (child.Atom == "/")
                    {
                        afterSlash = true;
                        continue;
                    }
                    if (child.Atom == ".")
                    {
                        continue;
                    }

                    if (afterSlash)
                    {
                        if (definition != null) definition.Locals.Add(child.Atom);
                        _variables.Add(child.Atom);
                    }
                    else
                    {
                        if (definition != null) definition.Parameters.Add(child.Atom);
                        _variables.Add(child.Atom);
                    }
                }
            }

            private static string BuildSignature(string name, LispNode argsNode)
            {
                StringBuilder sb = new StringBuilder();
                sb.Append('(').Append(name).Append(' ');
                if (argsNode != null && argsNode.IsList)
                {
                    for (int i = 0; i < argsNode.Children.Count; i++)
                    {
                        if (i > 0) sb.Append(' ');
                        sb.Append(argsNode.Children[i].RawText);
                    }
                }
                sb.Append(')');
                return sb.ToString();
            }

            public void Verify(LispNode node, LispAnalysisResult result,
                Dictionary<string, LispFunctionDefinition> externalFunctions, bool checkUnknown, int depth)
            {
                if (node == null || node.Quoted || depth > 256)
                {
                    return;
                }

                if (node.IsList)
                {
                    string head = node.Head;
                    LispNode headNode = node.HeadNode;

                    if (string.Equals(head, "defun", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(head, "defun-q", StringComparison.OrdinalIgnoreCase))
                    {
                        // 函数体从第 4 个元素开始。
                        for (int i = 3; i < node.Children.Count; i++)
                        {
                            Verify(node.Children[i], result, externalFunctions, checkUnknown, depth + 1);
                        }
                        return;
                    }

                    if (string.Equals(head, "lambda", StringComparison.OrdinalIgnoreCase))
                    {
                        for (int i = 2; i < node.Children.Count; i++)
                        {
                            Verify(node.Children[i], result, externalFunctions, checkUnknown, depth + 1);
                        }
                        return;
                    }

                    if (string.Equals(head, "quote", StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }

                    if (string.Equals(head, "function", StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }

                    bool isDottedPair = node.Children.Count >= 2
                        && node.Children[1].IsAtom
                        && node.Children[1].Atom == ".";

                    if (!isDottedPair && headNode != null && headNode.Atom.Length > 0 && !headNode.IsNumber)
                    {
                        VerifyCall(node, headNode, result, externalFunctions, checkUnknown);
                    }

                    for (int i = 1; i < node.Children.Count; i++)
                    {
                        Verify(node.Children[i], result, externalFunctions, checkUnknown, depth + 1);
                    }
                }
            }

            private void VerifyCall(LispNode node, LispNode headNode, LispAnalysisResult result,
                Dictionary<string, LispFunctionDefinition> externalFunctions, bool checkUnknown)
            {
                string head = (headNode.Atom ?? string.Empty).ToLowerInvariant();
                int argCount = node.Children.Count - 1;

                LispBuiltinFunction builtin = LispFunctionDatabase.Instance.Find(head);
                LispFunctionDefinition userFunction = null;
                bool hasUserFunction = false;
                if (_functions != null && _functions.TryGetValue(head, out userFunction))
                {
                    hasUserFunction = true;
                }
                else if (externalFunctions != null && externalFunctions.TryGetValue(head, out userFunction))
                {
                    hasUserFunction = true;
                }

                if (builtin != null)
                {
                    if (!SpecialForms.Contains(head))
                    {
                        if (builtin.MinArgs >= 0 && argCount < builtin.MinArgs)
                        {
                            AddSemantic(result, DiagnosticSeverity.Warning, "LSP101",
                                string.Format(CultureInfo.InvariantCulture,
                                    "{0} 至少需要 {1} 个参数，当前只有 {2} 个。", builtin.Name, builtin.MinArgs, argCount),
                                headNode, "检查调用参数；括号内的函数名本身不算参数。");
                        }
                        else if (builtin.MaxArgs >= 0 && argCount > builtin.MaxArgs)
                        {
                            AddSemantic(result, DiagnosticSeverity.Warning, "LSP101",
                                string.Format(CultureInfo.InvariantCulture,
                                    "{0} 最多接受 {1} 个参数，当前有 {2} 个。", builtin.Name, builtin.MaxArgs, argCount),
                                headNode, "检查是否多传了参数，或把多余表达式放进 (progn ...)。");
                        }
                    }
                    return;
                }

                if (hasUserFunction)
                {
                    // 同名多文件重复定义时签名不明确，跳过参数个数校验，避免误报。
                    if (!userFunction.IsAmbiguous)
                    {
                        if (!userFunction.IsCommand && userFunction.Parameters.Count > 0)
                        {
                            int expected = userFunction.Parameters.Count;
                            if (argCount != expected)
                            {
                                AddSemantic(result, DiagnosticSeverity.Warning, "LSP102",
                                    string.Format(CultureInfo.InvariantCulture,
                                        "调用用户函数 {0} 需要 {1} 个参数，当前有 {2} 个。",
                                        userFunction.Name, expected, argCount),
                                    headNode, "检查函数定义和调用处的参数个数。");
                            }
                        }
                        else if (!userFunction.IsCommand && userFunction.Parameters.Count == 0 && argCount > 0)
                        {
                            AddSemantic(result, DiagnosticSeverity.Warning, "LSP102",
                                string.Format(CultureInfo.InvariantCulture,
                                    "用户函数 {0} 没有参数，但调用时传入了 {1} 个。", userFunction.Name, argCount),
                                headNode, "删除多余参数，或在函数定义中声明参数。");
                        }
                    }
                    return;
                }

                if (!checkUnknown)
                {
                    return;
                }

                if (_variables != null && _variables.Contains(head))
                {
                    // 可能是函数变量，例如 (setq f 'foo) 后调用 (f)。
                    return;
                }

                if (SpecialForms.Contains(head) || string.Equals(head, "t", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(head, "nil", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                if (head.StartsWith("c:", StringComparison.OrdinalIgnoreCase))
                {
                    AddUnknown(result, headNode, head, true);
                    return;
                }

                AddUnknown(result, headNode, head, false);
            }

            private static void AddUnknown(LispAnalysisResult result, LispNode headNode, string head, bool command)
            {
                if (result.UnknownFunctions.Count >= 500)
                {
                    return;
                }

                result.UnknownFunctions.Add(head);
                AddSemantic(result, DiagnosticSeverity.Warning, "LSP100",
                    command
                        ? "未知命令函数：" + head + "（当前文件和已索引文件中都没有定义）"
                        : "未知函数：" + head + "（不是 AutoLISP 内置函数，也未在当前文件或已索引文件中定义）",
                    headNode,
                    "检查拼写；如果函数在其它 LISP 文件中，请打开该文件或把所在目录设为工作区；如果它是函数变量，可忽略此警告。",
                    head);
            }

            private static void AddSemantic(LispAnalysisResult result, DiagnosticSeverity severity,
                string code, string message, LispNode node, string suggestion, string symbolName = null)
            {
                result.Diagnostics.Add(new LispDiagnostic
                {
                    Severity = severity,
                    Code = code,
                    Message = message,
                    Line = node.Line,
                    Column = node.Column,
                    EndLine = node.EndLine,
                    EndColumn = node.EndColumn,
                    Suggestion = suggestion ?? string.Empty,
                    SymbolName = symbolName
                });
            }
        }
    }
}
