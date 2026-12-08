using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FreePress.Debugger.Core
{
    /// <summary>
    /// 独立的 AutoLISP 语法检查器：不依赖 AutoCAD，也不依赖反编译源码。
    /// 返回顶层表单（逐表单调试用）以及带行/列的诊断信息。
    /// </summary>
    public static class LispSyntaxChecker
    {
        public static LispCheckResult Check(string text)
        {
            LispCheckResult result = new LispCheckResult();
            if (text == null)
            {
                text = string.Empty;
            }

            result.LineCount = TextFileReader.CountLines(text);
            Parser parser = new Parser(text, result);
            parser.Parse();
            result.Diagnostics.Sort(CompareDiagnostics);
            return result;
        }

        private static int CompareDiagnostics(LispDiagnostic a, LispDiagnostic b)
        {
            int c = a.Line.CompareTo(b.Line);
            if (c != 0) return c;
            c = a.Column.CompareTo(b.Column);
            if (c != 0) return c;
            c = a.Severity.CompareTo(b.Severity);
            if (c != 0) return c;
            return string.CompareOrdinal(a.Code, b.Code);
        }

        private enum NodeKind
        {
            Atom,
            String,
            List
        }

        private sealed class Node
        {
            public NodeKind Kind;
            public int Start;
            public int End;
            public string Atom;
            public List<Node> Children;
            public bool Quoted;
            public bool Unterminated;
        }

        private sealed class Parser
        {
            private const int MaxDepth = 512;
            private const int MaxDiagnostics = 1000;

            private readonly string _text;
            private readonly LispCheckResult _result;
            private readonly int[] _lineStarts;
            private readonly HashSet<string> _seen;
            private readonly Dictionary<string, LispFunctionInfo> _functions;
            private int _pos;
            private int _depth;
            private int _deferredDepth;
            private bool _tooManyDiagnostics;

            public Parser(string text, LispCheckResult result)
            {
                _text = text ?? string.Empty;
                _result = result;
                _lineStarts = BuildLineStarts(_text);
                _seen = new HashSet<string>(StringComparer.Ordinal);
                _functions = new Dictionary<string, LispFunctionInfo>(StringComparer.OrdinalIgnoreCase);
            }

            public void Parse()
            {
                while (_pos < _text.Length)
                {
                    SkipTrivia();
                    if (_pos >= _text.Length)
                    {
                        break;
                    }

                    int before = _pos;
                    Node node = ParseNode();
                    if (node == null)
                    {
                        if (_pos <= before)
                        {
                            _pos++;
                        }
                        continue;
                    }

                    if (node.Kind == NodeKind.List && node.Unterminated && node.Start == before)
                    {
                        // 仍然记录这个顶层表单，便于逐表单调试时定位。
                    }

                    LispForm form = new LispForm
                    {
                        Index = _result.Forms.Count,
                        StartLine = GetLine(node.Start),
                        StartColumn = GetColumn(node.Start),
                        Head = GetHead(node),
                        IsList = node.Kind == NodeKind.List,
                        Text = _text.Substring(node.Start, Math.Max(0, node.End - node.Start))
                    };
                    int lastPos = node.End > node.Start ? node.End - 1 : node.Start;
                    form.EndLine = GetLine(lastPos);
                    form.EndColumn = GetColumn(lastPos) + 1;
                    _result.Forms.Add(form);

                    ValidateNode(node);
                }
            }

            private Node ParseNode()
            {
                SkipTrivia();
                if (_pos >= _text.Length)
                {
                    return null;
                }

                char c = _text[_pos];
                if (c == ')')
                {
                    int p = _pos;
                    _pos++;
                    AddDiagnostic(DiagnosticSeverity.Error, "LSP004", "多余的右括号",
                        p, p, "删除多余的 )，或检查前面是否漏写了 (。");
                    return null;
                }

                if (c == '(')
                {
                    return ParseList();
                }

                if (c == '"')
                {
                    return ParseString();
                }

                if (c == '\'')
                {
                    int start = _pos;
                    _pos++;
                    Node child = ParseNode();
                    if (child == null)
                    {
                        AddDiagnostic(DiagnosticSeverity.Error, "LSP006", "quote 后缺少表达式",
                            start, Math.Max(start, _pos - 1), "在 ' 后面补一个表达式，例如 '(1 2) 或 'symbol。");
                        return new Node { Kind = NodeKind.Atom, Start = start, End = _pos, Atom = "'" };
                    }
                    child.Start = start;
                    child.Quoted = true;
                    return child;
                }

                if (c == '|')
                {
                    return ParseEscapedSymbol();
                }

                return ParseAtom();
            }

            private Node ParseList()
            {
                int start = _pos;
                _pos++;

                Node node = new Node
                {
                    Kind = NodeKind.List,
                    Start = start,
                    Children = new List<Node>()
                };

                if (_depth >= MaxDepth)
                {
                    AddDiagnostic(DiagnosticSeverity.Error, "LSP007", "表达式嵌套过深，无法继续检查",
                        start, start, "请检查是否有大量连续左括号，或把代码拆分成更小的函数。");
                    SkipListBody(start, node);
                    return node;
                }

                _depth++;
                try
                {
                    while (true)
                    {
                        SkipTrivia();
                        if (_pos >= _text.Length)
                        {
                            node.Unterminated = true;
                            node.End = _text.Length;
                            AddDiagnostic(DiagnosticSeverity.Error, "LSP003", "左括号没有闭合",
                                start, Math.Max(start, _text.Length - 1),
                                "在文件末尾或该表达式结束处补上 )。");
                            break;
                        }

                        if (_text[_pos] == ')')
                        {
                            _pos++;
                            node.End = _pos;
                            break;
                        }

                        int before = _pos;
                        Node child = ParseNode();
                        if (child != null)
                        {
                            node.Children.Add(child);
                        }
                        else if (_pos <= before)
                        {
                            _pos++;
                        }
                    }
                }
                finally
                {
                    _depth--;
                }

                if (node.End == 0)
                {
                    node.End = _pos;
                }
                return node;
            }

            private void SkipListBody(int start, Node node)
            {
                int level = 1;
                _pos = start + 1;
                while (_pos < _text.Length && level > 0)
                {
                    char c = _text[_pos];
                    if (c == '(')
                    {
                        level++;
                    }
                    else if (c == ')')
                    {
                        level--;
                    }
                    _pos++;
                }
                node.End = _pos;
                node.Unterminated = level > 0;
            }

            private Node ParseString()
            {
                int start = _pos;
                _pos++;
                bool closed = false;

                while (_pos < _text.Length)
                {
                    char c = _text[_pos];
                    if (c == '\\')
                    {
                        _pos += _pos + 1 < _text.Length ? 2 : 1;
                        continue;
                    }
                    if (c == '"')
                    {
                        _pos++;
                        closed = true;
                        break;
                    }
                    _pos++;
                }

                if (!closed)
                {
                    AddDiagnostic(DiagnosticSeverity.Error, "LSP001", "字符串缺少结束双引号",
                        start, Math.Max(start, _text.Length - 1),
                        "检查该字符串是否缺少结尾的 \"；字符串内部的双引号要写成 \\\"。");
                }

                return new Node { Kind = NodeKind.String, Start = start, End = _pos };
            }

            private Node ParseEscapedSymbol()
            {
                int start = _pos;
                _pos++;
                bool closed = false;
                while (_pos < _text.Length)
                {
                    char c = _text[_pos];
                    if (c == '\\')
                    {
                        _pos += _pos + 1 < _text.Length ? 2 : 1;
                        continue;
                    }
                    if (c == '|')
                    {
                        _pos++;
                        closed = true;
                        break;
                    }
                    _pos++;
                }

                if (!closed)
                {
                    AddDiagnostic(DiagnosticSeverity.Error, "LSP005", "竖线符号没有结束",
                        start, Math.Max(start, _text.Length - 1), "在符号末尾补上 |。");
                }

                return new Node
                {
                    Kind = NodeKind.Atom,
                    Start = start,
                    End = _pos,
                    Atom = _text.Substring(start, Math.Max(0, _pos - start))
                };
            }

            private Node ParseAtom()
            {
                int start = _pos;
                while (_pos < _text.Length)
                {
                    char c = _text[_pos];
                    if (char.IsWhiteSpace(c) || c == '(' || c == ')' || c == '"' || c == ';' || c == '\'' || c == '|')
                    {
                        break;
                    }
                    _pos++;
                }

                if (_pos == start)
                {
                    _pos++;
                }

                return new Node
                {
                    Kind = NodeKind.Atom,
                    Start = start,
                    End = _pos,
                    Atom = _text.Substring(start, Math.Max(0, _pos - start))
                };
            }

            private void SkipTrivia()
            {
                while (_pos < _text.Length)
                {
                    char c = _text[_pos];
                    if (char.IsWhiteSpace(c))
                    {
                        _pos++;
                        continue;
                    }

                    if (c == ';')
                    {
                        if (_pos + 1 < _text.Length && _text[_pos + 1] == '|')
                        {
                            int start = _pos;
                            _pos += 2;
                            int level = 1;
                            while (_pos < _text.Length)
                            {
                                if (_pos + 1 < _text.Length && _text[_pos] == ';' && _text[_pos + 1] == '|')
                                {
                                    level++;
                                    _pos += 2;
                                }
                                else if (_pos + 1 < _text.Length && _text[_pos] == '|' && _text[_pos + 1] == ';')
                                {
                                    level--;
                                    _pos += 2;
                                    if (level == 0)
                                    {
                                        break;
                                    }
                                }
                                else
                                {
                                    _pos++;
                                }
                            }

                            if (level > 0)
                            {
                                AddDiagnostic(DiagnosticSeverity.Error, "LSP002", "块注释没有结束（缺少 |;）",
                                    start, Math.Max(start, _text.Length - 1), "在注释末尾补上 |;。");
                            }
                            continue;
                        }

                        while (_pos < _text.Length && _text[_pos] != '\n')
                        {
                            _pos++;
                        }
                        continue;
                    }

                    break;
                }
            }

            private void ValidateNode(Node node)
            {
                if (node == null || node.Kind != NodeKind.List || node.Quoted)
                {
                    return;
                }

                string head = GetHead(node);
                if (node.Unterminated)
                {
                    // 少一个右括号的典型形态：外层的 defun 一直没闭合，
                    // 后面的 defun 被吞进它的函数体。此时其他检查都会跳过，
                    // 但嵌套结构仍要提示，否则只能看到一个笼统的“左括号没有闭合”。
                    if (head == "defun" || head == "defun-q")
                    {
                        CheckNestedDefun(node, head);
                    }
                    return;
                }

                if (head.Length == 0)
                {
                    ValidateChildren(node);
                    return;
                }

                switch (head)
                {
                    case "defun":
                    case "defun-q":
                        ValidateDefun(node, head);
                        break;
                    case "setq":
                        ValidateSetq(node);
                        break;
                    case "if":
                        ValidateIf(node);
                        break;
                    case "while":
                        if (node.Children.Count - 1 < 1)
                        {
                            AddNodeDiagnostic(DiagnosticSeverity.Error, "LSP032",
                                "while 至少需要 1 个参数：条件", node,
                                "语法：(while 条件 [循环体...])；循环体可以省略，通常用于等待用户输入。");
                        }
                        ValidateChildren(node);
                        break;
                    case "foreach":
                        if (node.Children.Count - 1 < 2)
                        {
                            AddNodeDiagnostic(DiagnosticSeverity.Error, "LSP033",
                                "foreach 至少需要 2 个参数：变量、列表", node,
                                "语法：(foreach 变量 列表 [循环体...])");
                        }
                        ValidateChildren(node);
                        break;
                    case "lambda":
                        if (node.Children.Count < 2)
                        {
                            AddNodeDiagnostic(DiagnosticSeverity.Error, "LSP034",
                                "lambda 缺少参数表", node,
                                "语法：(lambda (参数...) 表达式...)");
                        }
                        else
                        {
                            Node lambdaArgs = node.Children[1];
                            if (lambdaArgs.Kind != NodeKind.List && !IsNilArgList(lambdaArgs))
                            {
                                AddNodeDiagnostic(DiagnosticSeverity.Error, "LSP039",
                                    "lambda 的参数表必须是列表", lambdaArgs,
                                    "即使没有参数也要写成空列表 () 或 nil，例如 (lambda () nil)。");
                            }
                            else
                            {
                                ValidateArgumentDuplicates(lambdaArgs);
                            }

                            if (node.Children.Count < 3)
                            {
                                AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP035",
                                    "lambda 没有函数体（调用时返回 nil）", node,
                                    "在参数表后至少写一个表达式。");
                            }
                            else
                            {
                                _deferredDepth++;
                                try
                                {
                                    for (int i = 2; i < node.Children.Count; i++)
                                    {
                                        ValidateNode(node.Children[i]);
                                    }
                                }
                                finally
                                {
                                    _deferredDepth--;
                                }
                            }
                        }
                        break;
                    case "cond":
                        if (node.Children.Count <= 1)
                        {
                            AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP037", "cond 没有分支", node,
                                "语法：(cond (测试1 表达式...) (测试2 表达式...) ...)");
                        }
                        else
                        {
                            for (int i = 1; i < node.Children.Count; i++)
                            {
                                Node clause = node.Children[i];
                                if (clause.Kind != NodeKind.List)
                                {
                                    AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP036",
                                        "cond 的每个分支都必须是列表", clause,
                                        "把分支写成 (测试 表达式...)，例如 (t nil)。");
                                }
                            }
                        }
                        ValidateChildren(node);
                        break;
                    case "quote":
                        if (node.Children.Count != 2)
                        {
                            AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP038",
                                "quote 只接受 1 个参数", node,
                                "用 '表达式 或 (quote 表达式) 表示引用。");
                        }
                        break;
                    case "function":
                        if (node.Children.Count != 2)
                        {
                            AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP038",
                                "function 只接受 1 个参数", node,
                                "用 #'函数 或 (function 函数) 表示函数引用。");
                        }
                        break;
                    case "exit":
                        if (node.Children.Count == 1 && _deferredDepth == 0)
                        {
                            AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP050",
                                "加载时调用 exit 会直接退出 AutoCAD，不执行正常清理", node,
                                "确认这是有意行为；调试时建议先注释掉。");
                        }
                        ValidateChildren(node);
                        break;
                    case "quit":
                        if (_deferredDepth == 0)
                        {
                            AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP050",
                                "加载时调用 quit 会结束当前运行/退出 CAD，未保存的图纸改动可能丢失", node,
                                "确认这是有意行为；需要退出请改成由命令触发。");
                        }
                        ValidateChildren(node);
                        break;
                    case "startapp":
                        if (_deferredDepth == 0)
                        {
                            AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP050",
                                "startapp 会启动外部可执行程序，随图档加载时容易被安全策略拦截，也有执行风险", node,
                                "确认程序路径可信；只在需要时由命令触发。");
                        }
                        ValidateChildren(node);
                        break;
                    default:
                        ValidateChildren(node);
                        break;
                }
            }

            private void ValidateChildren(Node node)
            {
                if (node.Children == null)
                {
                    return;
                }

                for (int i = 0; i < node.Children.Count; i++)
                {
                    ValidateNode(node.Children[i]);
                }
            }

            private void ValidateDefun(Node node, string head)
            {
                if (node.Children.Count < 3)
                {
                    AddNodeDiagnostic(DiagnosticSeverity.Error, "LSP010",
                        head + " 定义不完整：缺少函数名或参数表", node,
                        "语法：(defun 函数名 (参数...) 表达式...)");
                    return;
                }

                Node nameNode = node.Children[1];
                string functionName = null;
                if (nameNode.Kind != NodeKind.Atom)
                {
                    AddNodeDiagnostic(DiagnosticSeverity.Error, "LSP011",
                        head + " 的函数名必须是符号", nameNode,
                        "函数名不能是字符串、数字或列表。");
                }
                else
                {
                    functionName = nameNode.Atom;
                }

                Node argsNode = node.Children[2];
                if (argsNode.Kind != NodeKind.List && !IsNilArgList(argsNode))
                {
                    AddNodeDiagnostic(DiagnosticSeverity.Error, "LSP012",
                        head + " 的参数表必须是列表", argsNode,
                        "即使没有参数也要写成空列表 () 或 nil，例如 (defun f () nil)。");
                }
                else
                {
                    ValidateArgumentDuplicates(argsNode);
                }

                if (node.Children.Count == 3)
                {
                    AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP013",
                        head + " 没有函数体（调用时返回 nil）", node,
                        "在参数表后至少写一个表达式；若确实要空函数，可写 (defun f () nil)。");
                }

                if (functionName != null)
                {
                    bool isCommand = functionName.StartsWith("c:", StringComparison.OrdinalIgnoreCase);
                    if (isCommand && argsNode.Kind == NodeKind.List && CountDefunParameters(argsNode) > 0)
                    {
                        AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP015",
                            "命令函数 " + functionName + " 不建议带参数", node,
                            "AutoCAD 命令通过命令行调用，不会传入 LISP 参数。局部变量请写在 / 后面，例如 (defun c:x (/ a b) ...)。");
                    }

                    LispFunctionInfo existing;
                    if (_functions.TryGetValue(functionName, out existing))
                    {
                        AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP016",
                            "函数重复定义：" + functionName + "（首次定义在第 " + existing.Line + " 行）",
                            node, "确认是否重复加载了同一段代码，或改掉重复的函数名。");
                    }
                    else
                    {
                        LispFunctionInfo info = new LispFunctionInfo
                        {
                            Name = functionName,
                            Line = GetLine(node.Start),
                            Column = GetColumn(node.Start),
                            IsCommand = isCommand
                        };
                        _functions[functionName] = info;
                        _result.Functions.Add(info);
                    }
                }

                if (node.Children.Count > 3)
                {
                    CheckNestedDefun(node, head);

                    _deferredDepth++;
                    try
                    {
                        for (int i = 3; i < node.Children.Count; i++)
                        {
                            ValidateNode(node.Children[i]);
                        }
                    }
                    finally
                    {
                        _deferredDepth--;
                    }
                }
            }

            /// <summary>
            /// 提示“函数体里又定义了另一个函数”：括号总数可能仍然平衡，
            /// AutoCAD 加载也不会报错，但这种结构通常意味着少了一个右括号。
            /// </summary>
            private void CheckNestedDefun(Node node, string head)
            {
                if (node.Children == null || node.Children.Count <= 3)
                {
                    return;
                }

                Node nested = FindNestedDefunInBody(node);
                if (nested == null)
                {
                    return;
                }

                string functionName = head;
                if (node.Children.Count > 1 && node.Children[1].Kind == NodeKind.Atom)
                {
                    functionName = node.Children[1].Atom;
                }

                string nestedName = GetNestedDefunName(nested);

                // *error* 是 AutoLISP 的标准错误处理器写法：命令里先 (setq *error* ...)
                // 或 (defun *error* ...)，命令结束再还原。它天然是"函数体里再定义"，
                // 报出来只会把每个正常命令都标成错误，所以整个跳过。
                // 也要容得下 Free_*error* 这类给错误处理器起的前缀名。
                if (nestedName.IndexOf("*error*", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return;
                }

                // 其余嵌套定义同样合法（局部辅助函数很常见），只在"少一个右括号"这个
                // 真正可疑的场景下才值得提醒 —— 所以给 Warning，不给 Error。
                AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP040",
                    functionName + " 的函数体里又定义了 " + nestedName,
                    nested,
                    "这种写法语法合法，但通常是从第 " + GetLine(node.Start)
                    + " 行开始的表达式少了一个右括号：请检查括号配对，"
                    + "若确实要嵌套定义函数，可改用 (defun) 之外的写法或忽略此提示。");
            }

            private Node FindNestedDefunInBody(Node defunNode)
            {
                for (int i = 3; i < defunNode.Children.Count; i++)
                {
                    Node found = FindNestedDefun(defunNode.Children[i]);
                    if (found != null)
                    {
                        return found;
                    }
                }
                return null;
            }

            private Node FindNestedDefun(Node node)
            {
                if (node == null || node.Kind != NodeKind.List || node.Quoted || node.Children == null)
                {
                    return null;
                }

                string head = GetHead(node);
                if (head == "defun" || head == "defun-q")
                {
                    return node;
                }
                if (node.Unterminated)
                {
                    // 未闭合的列表内部已经不可靠，不再往里递归。
                    return null;
                }
                if (head == "lambda" || head == "quote" || head == "function")
                {
                    return null;
                }

                for (int i = 0; i < node.Children.Count; i++)
                {
                    Node found = FindNestedDefun(node.Children[i]);
                    if (found != null)
                    {
                        return found;
                    }
                }
                return null;
            }

            private static string GetNestedDefunName(Node node)
            {
                if (node.Children != null && node.Children.Count > 1
                    && node.Children[1].Kind == NodeKind.Atom)
                {
                    return node.Children[1].Atom;
                }
                return "另一个函数";
            }

            private static bool IsNilArgList(Node argsNode)
            {
                return argsNode != null
                    && argsNode.Kind == NodeKind.Atom
                    && string.Equals(argsNode.Atom, "nil", StringComparison.OrdinalIgnoreCase);
            }

            private void ValidateArgumentDuplicates(Node argsNode)
            {
                if (argsNode == null || argsNode.Kind != NodeKind.List)
                {
                    return;
                }

                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < argsNode.Children.Count; i++)
                {
                    Node arg = argsNode.Children[i];
                    if (arg.Kind != NodeKind.Atom || arg.Atom == "." || arg.Atom == "/")
                    {
                        continue;
                    }

                    if (!seen.Add(arg.Atom))
                    {
                        AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP014",
                            "参数重复：" + arg.Atom, arg,
                            "删除重复的参数名。");
                    }
                }
            }

            private static int CountDefunParameters(Node argsNode)
            {
                if (argsNode == null || argsNode.Kind != NodeKind.List)
                {
                    return 0;
                }

                int count = 0;
                for (int i = 0; i < argsNode.Children.Count; i++)
                {
                    Node child = argsNode.Children[i];
                    if (child.Kind != NodeKind.Atom)
                    {
                        continue;
                    }
                    if (child.Atom == "/" || child.Atom == ".")
                    {
                        break;
                    }
                    count++;
                }
                return count;
            }

            private void ValidateSetq(Node node)
            {
                int count = node.Children.Count - 1;
                if (count == 0)
                {
                    AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP020", "setq 参数太少", node,
                        "语法：(setq 变量 值 ...)");
                    return;
                }

                if (count % 2 != 0)
                {
                    AddNodeDiagnostic(DiagnosticSeverity.Error, "LSP021",
                        "setq 变量名与值必须成对（当前有 " + count.ToString(CultureInfo.InvariantCulture) + " 个参数）",
                        node, "语法：(setq 变量1 值1 变量2 值2 ...)，变量和值必须成对。");
                }

                for (int i = 1; i + 1 < node.Children.Count; i += 2)
                {
                    Node variable = node.Children[i];
                    if (variable.Kind != NodeKind.Atom)
                    {
                        AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP022",
                            "setq 的变量名必须是符号", variable,
                            "变量名不能是字符串、数字或列表。");
                    }
                    ValidateNode(node.Children[i + 1]);
                }
            }

            private void ValidateIf(Node node)
            {
                int count = node.Children.Count - 1;
                if (count < 2)
                {
                    AddNodeDiagnostic(DiagnosticSeverity.Error, "LSP030",
                        "if 至少需要 2 个参数：条件、真分支", node,
                        "语法：(if 条件 真分支 [假分支])");
                }
                else if (count > 3)
                {
                    AddNodeDiagnostic(DiagnosticSeverity.Warning, "LSP031",
                        "if 参数过多（最多 3 个）", node,
                        "把多余表达式放到 (progn ...) 中。");
                }
                ValidateChildren(node);
            }

            private void AddNodeDiagnostic(DiagnosticSeverity severity, string code, string message, Node node, string suggestion)
            {
                int end = node.End > node.Start ? node.End - 1 : node.Start;
                AddDiagnostic(severity, code, message, node.Start, end, suggestion);
            }

            private void AddDiagnostic(DiagnosticSeverity severity, string code, string message,
                int start, int end, string suggestion)
            {
                if (_tooManyDiagnostics)
                {
                    return;
                }

                string key = code + "|" + start.ToString(CultureInfo.InvariantCulture) + "|" + message;
                if (!_seen.Add(key))
                {
                    return;
                }

                if (_result.Diagnostics.Count >= MaxDiagnostics)
                {
                    _tooManyDiagnostics = true;
                    LispDiagnostic limit = new LispDiagnostic
                    {
                        Severity = DiagnosticSeverity.Warning,
                        Code = "LSP999",
                        Message = "诊断信息超过 " + MaxDiagnostics.ToString(CultureInfo.InvariantCulture) + " 条，后续信息已省略",
                        Line = GetLine(start),
                        Column = GetColumn(start),
                        EndLine = GetLine(start),
                        EndColumn = GetColumn(start) + 1,
                        Suggestion = "请先修复前面的错误。"
                    };
                    _result.Diagnostics.Add(limit);
                    return;
                }

                if (start < 0) start = 0;
                if (start > _text.Length) start = _text.Length;
                if (end < start) end = start;
                if (end > _text.Length) end = _text.Length;

                LispDiagnostic diag = new LispDiagnostic
                {
                    Severity = severity,
                    Code = code,
                    Message = message,
                    Line = GetLine(start),
                    Column = GetColumn(start),
                    EndLine = GetLine(end),
                    EndColumn = GetColumn(end) + 1,
                    Suggestion = suggestion ?? string.Empty
                };
                _result.Diagnostics.Add(diag);
            }

            private static string GetHead(Node node)
            {
                if (node == null)
                {
                    return string.Empty;
                }
                if (node.Kind == NodeKind.Atom)
                {
                    return (node.Atom ?? string.Empty).ToLowerInvariant();
                }
                if (node.Kind == NodeKind.List && node.Children != null && node.Children.Count > 0)
                {
                    Node first = node.Children[0];
                    if (first.Kind == NodeKind.Atom && !first.Quoted)
                    {
                        return (first.Atom ?? string.Empty).ToLowerInvariant();
                    }
                }
                return string.Empty;
            }

            private static int[] BuildLineStarts(string text)
            {
                List<int> starts = new List<int>();
                starts.Add(0);
                for (int i = 0; i < text.Length; i++)
                {
                    if (text[i] == '\n')
                    {
                        starts.Add(i + 1);
                    }
                }
                return starts.ToArray();
            }

            private int GetLine(int pos)
            {
                int index = FindLineIndex(pos);
                return index + 1;
            }

            private int GetColumn(int pos)
            {
                int index = FindLineIndex(pos);
                return pos - _lineStarts[index] + 1;
            }

            private int FindLineIndex(int pos)
            {
                if (pos < 0)
                {
                    pos = 0;
                }
                if (pos > _text.Length)
                {
                    pos = _text.Length;
                }

                int index = Array.BinarySearch(_lineStarts, pos);
                if (index < 0)
                {
                    index = ~index - 1;
                }
                if (index < 0)
                {
                    index = 0;
                }
                return index;
            }
        }
    }
}
