using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FreePress.Debugger.Core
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

            // 系统变量：只进补全，不进函数字典，因此 (clayer) 这类写法仍会被当作未知函数。
            if (database != null)
            {
                foreach (string variable in database.GetSystemVariableCompletions(normalized, 40))
                {
                    if (seen.Add(variable))
                    {
                        items.Add(new LispCompletionItem(variable, LispCompletionKind.Variable, "系统变量"));
                    }
                }
            }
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
                        CheckDefunRules(node, result);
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

                    CheckNodeRules(node, result);

                    for (int i = 1; i < node.Children.Count; i++)
                    {
                        Verify(node.Children[i], result, externalFunctions, checkUnknown, depth + 1);
                    }
                }
            }

            /// <summary>
            /// defun 级规则：
            ///   LSP106 —— 自定义函数与内置/OpenDCL 函数同名，会遮蔽库定义；
            ///   LSP110 —— 形参在函数体里完全没出现；
            ///   LSP105 —— 局部变量（/ 之后）在函数体里完全没出现，多半是残留。
            /// 只看「完全没出现」，赋值过但没读取的不报，避免噪声。
            /// </summary>
            private static void CheckDefunRules(LispNode node, LispAnalysisResult result)
            {
                if (node.Children.Count < 3)
                {
                    return;
                }

                LispNode nameNode = node.Children[1];
                LispNode argsNode = node.Children[2];
                string name = nameNode != null && nameNode.IsAtom ? nameNode.Atom : null;
                if (string.IsNullOrEmpty(name))
                {
                    return;
                }

                bool isCommand = name.StartsWith("c:", StringComparison.OrdinalIgnoreCase);
                if (!isCommand && LispFunctionDatabase.Instance.Contains(name))
                {
                    AddSemantic(result, DiagnosticSeverity.Warning, "LSP106",
                        "自定义函数 " + name + " 与内置函数同名，定义后内置版本会被遮蔽，调用行为可能和预期不一致。",
                        nameNode, "改用带前缀的名字（如 my-" + name + "）避免遮蔽内置函数。");
                }

                if (argsNode == null || !argsNode.IsList)
                {
                    return;
                }

                List<string> locals = new List<string>();
                List<string> parameters = new List<string>();
                bool afterSlash = false;
                for (int i = 0; i < argsNode.Children.Count; i++)
                {
                    LispNode child = argsNode.Children[i];
                    if (child == null || !child.IsAtom)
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
                        locals.Add(child.Atom);
                    }
                    else
                    {
                        parameters.Add(child.Atom);
                    }
                }

                if (locals.Count == 0 && parameters.Count == 0)
                {
                    return;
                }

                HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 3; i < node.Children.Count; i++)
                {
                    CollectAtoms(node.Children[i], used);
                }

                // 形参没用到：调用方却必须为它传值，通常是改了函数忘了同步
                for (int i = 0; i < parameters.Count; i++)
                {
                    if (!used.Contains(parameters[i]))
                    {
                        AddSemantic(result, DiagnosticSeverity.Info, "LSP110",
                            "形参 " + parameters[i] + " 在函数体里没有用到，调用方却必须为它传值。",
                            argsNode, "确认是否漏写了使用处；确认不用就删掉这个形参，同时检查各处调用有没有多传参数。");
                    }
                }

                for (int i = 0; i < locals.Count; i++)
                {
                    if (!used.Contains(locals[i]))
                    {
                        AddSemantic(result, DiagnosticSeverity.Info, "LSP105",
                            "局部变量 " + locals[i] + " 声明后没有任何使用，可以删除。",
                            argsNode, "确认是否漏写了使用处；确认不用就删掉这个局部变量。");
                    }
                }
            }

            /// <summary>
            /// 通用节点规则（与函数是不是内置无关）：
            ///   LSP111 —— if / while / repeat 的条件是字面常量，永远走同一条路径；
            ///   LSP112 —— if 的两个分支文本完全相同；
            ///   LSP113 —— 拿同一个值和自己比较（= x x），结果恒定；
            ///   LSP114 —— 循环里用 strcat 往同一个字符串上累积，长度越大复制越贵。
            /// </summary>
            private static void CheckNodeRules(LispNode node, LispAnalysisResult result)
            {
                if (node == null || !node.IsList || node.Children.Count < 2)
                {
                    return;
                }

                string head = (node.Head ?? string.Empty).ToLowerInvariant();
                switch (head)
                {
                    case "if":
                        CheckConstantCondition(node, result, "if");
                        CheckIdenticalBranches(node, result);
                        break;
                    case "while":
                    case "repeat":
                        CheckConstantCondition(node, result, head);
                        CheckStringAccumulation(node, result, head);
                        break;
                    case "=":
                    case "eq":
                    case "equal":
                    case "/=":
                    case "<":
                    case ">":
                    case "<=":
                    case ">=":
                        CheckSelfCompare(node, result, head);
                        break;
                }
            }

            private static void CheckConstantCondition(LispNode node, LispAnalysisResult result, string head)
            {
                LispNode condition = node.Children[1];
                if (!IsLiteralConstant(condition))
                {
                    return;
                }

                // (while t ...) 常和 (exit) 配合用来写"至少执行一次"的循环，不当问题报
                if (string.Equals(head, "while", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((condition.RawText ?? string.Empty).Trim(), "t", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                AddSemantic(result, DiagnosticSeverity.Warning, "LSP111",
                    head + " 的条件是常量 " + condition.RawText + "，这段代码每次都走同一条路径。",
                    node, "检查是不是本该写变量或函数调用；确实是写死的逻辑就删掉判断。");
            }

            private static bool IsLiteralConstant(LispNode node)
            {
                if (node == null || !node.IsAtom)
                {
                    return false;
                }

                string text = (node.RawText ?? string.Empty).Trim();
                if (text.Length == 0)
                {
                    return false;
                }
                if (string.Equals(text, "t", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(text, "nil", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                if (text.Length >= 2 && text[0] == '"' && text[text.Length - 1] == '"')
                {
                    return true;
                }
                return node.IsNumber;
            }

            private static void CheckIdenticalBranches(LispNode node, LispAnalysisResult result)
            {
                if (node.Children.Count < 4)
                {
                    return;
                }

                string yes = (node.Children[2] != null ? node.Children[2].RawText : null) ?? string.Empty;
                string no = (node.Children[3] != null ? node.Children[3].RawText : null) ?? string.Empty;
                if (yes.Length == 0 || no.Length == 0)
                {
                    return;
                }
                if (!string.Equals(yes.Trim(), no.Trim(), StringComparison.Ordinal))
                {
                    return;
                }

                AddSemantic(result, DiagnosticSeverity.Warning, "LSP112",
                    "if 的两个分支一模一样（" + yes.Trim() + "），条件判断不起作用。",
                    node, "把重复的表达式移到 if 外面，或检查是不是复制分支时改漏了。");
            }

            private static void CheckSelfCompare(LispNode node, LispAnalysisResult result, string head)
            {
                if (node.Children.Count < 3)
                {
                    return;
                }

                string left = (node.Children[1] != null ? node.Children[1].RawText : null) ?? string.Empty;
                string right = (node.Children[2] != null ? node.Children[2].RawText : null) ?? string.Empty;
                left = left.Trim();
                right = right.Trim();
                if (left.Length == 0 || !string.Equals(left, right, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                if (string.Equals(left, "t", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(left, "nil", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                AddSemantic(result, DiagnosticSeverity.Warning, "LSP113",
                    "比较的两边是同一个值（" + left + " " + head + " " + right + "），结果恒定。",
                    node, "检查是不是本该比较两个不同的变量；故意自比较就删掉这段判断。");
            }

            private static void CheckStringAccumulation(LispNode node, LispAnalysisResult result, string head)
            {
                HashSet<string> targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 2; i < node.Children.Count; i++)
                {
                    CollectStrcatSelfAssign(node.Children[i], targets);
                }

                foreach (string name in targets)
                {
                    AddSemantic(result, DiagnosticSeverity.Info, "LSP114",
                        "循环里用 (setq " + name + " (strcat " + name + " ...)) 不断拼接同一个字符串，每次都要整段复制。",
                        node, "改成把片段收集到列表，循环结束后 (apply 'strcat (reverse lst))，或预先算出总长用 substr 填充。");
                }
            }

            private static void CollectStrcatSelfAssign(LispNode node, HashSet<string> found)
            {
                if (node == null || node.Quoted)
                {
                    return;
                }
                if (!node.IsList)
                {
                    return;
                }

                string head = (node.Head ?? string.Empty).ToLowerInvariant();
                if (head == "setq")
                {
                    for (int i = 1; i + 1 < node.Children.Count; i += 2)
                    {
                        LispNode variable = node.Children[i];
                        LispNode value = node.Children[i + 1];
                        if (variable == null || !variable.IsAtom || string.IsNullOrEmpty(variable.Atom))
                        {
                            continue;
                        }
                        if (value == null || !value.IsList || value.Children.Count < 2)
                        {
                            continue;
                        }
                        if (!string.Equals(value.Head, "strcat", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        LispNode first = value.Children[1];
                        if (first != null && first.IsAtom &&
                            string.Equals((first.RawText ?? string.Empty).Trim(), variable.Atom, StringComparison.OrdinalIgnoreCase))
                        {
                            found.Add(variable.Atom);
                        }
                    }
                }

                for (int i = 0; i < node.Children.Count; i++)
                {
                    CollectStrcatSelfAssign(node.Children[i], found);
                }
            }

            private static void CollectAtoms(LispNode node, HashSet<string> used)
            {
                if (node == null)
                {
                    return;
                }
                if (node.IsAtom)
                {
                    if (!string.IsNullOrEmpty(node.Atom))
                    {
                        used.Add(node.Atom);
                    }
                    return;
                }
                if (node.Children == null)
                {
                    return;
                }
                for (int i = 0; i < node.Children.Count; i++)
                {
                    CollectAtoms(node.Children[i], used);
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
                            if (argCount > expected)
                            {
                                // 多传参数：AutoLISP 不会报错，但基本可以确定是写错了。
                                AddSemantic(result, DiagnosticSeverity.Warning, "LSP102",
                                    string.Format(CultureInfo.InvariantCulture,
                                        "调用用户函数 {0} 最多接受 {1} 个参数，当前有 {2} 个（多传 {3} 个）。",
                                        userFunction.Name, expected, argCount, argCount - expected),
                                    headNode, "检查函数定义和调用处的参数个数，或把多余表达式放进 (progn ...)。");
                            }
                            else if (argCount < expected)
                            {
                                // 少传参数：AutoLISP 合法，缺的参数按 nil 传入。
                                // 只在提示级别列出被省略的形参，便于发现“本该传却忘了传”的漏参。
                                string missing = JoinParameters(userFunction.Parameters, argCount);
                                AddSemantic(result, DiagnosticSeverity.Info, "LSP103",
                                    string.Format(CultureInfo.InvariantCulture,
                                        "调用用户函数 {0} 省略了尾部 {1} 个参数（{2}），AutoLISP 按 nil 传入。",
                                        userFunction.Name, expected - argCount, missing),
                                    headNode, "若函数体没有对 nil 做保护，请补齐这些实参。");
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

                // OpenDCL 面：给出最接近的真实函数名，比笼统的「未知函数」更好定位
                if (LispFunctionDatabase.IsOpenDclName(head))
                {
                    IList<string> guesses = LispFunctionDatabase.Instance.SuggestOpenDcl(head, 3);
                    string suggestion = guesses.Count > 0
                        ? "是否想写：" + string.Join(" / ", guesses) + "？"
                        : "DCL 函数名形如 dcl-Form-Show、dcl-Control-SetText；检查拼写，或确认已加载 FDCL 兼容层。";
                    result.UnknownFunctions.Add(head);
                    AddSemantic(result, DiagnosticSeverity.Warning, "LSP104",
                        "未知的 DCL 函数：" + head, headNode, suggestion, head);
                    return;
                }

                // FDCL 面：fdcl:* 是运行时扩展函数，给最接近的真实名字
                if (LispFunctionDatabase.IsFdclName(head))
                {
                    IList<string> fdclGuesses = LispFunctionDatabase.Instance.SuggestFdcl(head, 3);
                    string fdclSuggestion = fdclGuesses.Count > 0
                        ? "是否想写：" + string.Join(" / ", fdclGuesses) + "？"
                        : "FDCL 函数名形如 fdcl:ui-show、fdcl:cad-add-line；检查拼写，或确认已加载 FDCL 运行时。";
                    result.UnknownFunctions.Add(head);
                    AddSemantic(result, DiagnosticSeverity.Warning, "LSP107",
                        "未知的 FDCL 函数：" + head, headNode, fdclSuggestion, head);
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

            /// <summary>把从第 index 个起的形参名拼成 “b, c” 形式，用于提示省略了哪些参数。</summary>
            private static string JoinParameters(List<string> parameters, int index)
            {
                StringBuilder sb = new StringBuilder();
                for (int i = index; i < parameters.Count; i++)
                {
                    if (sb.Length > 0)
                    {
                        sb.Append(", ");
                    }
                    sb.Append(parameters[i]);
                }
                return sb.ToString();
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

