using System;
using System.Collections.Generic;
using System.Text;
using FreePress.LispDebugger.Core;

namespace FreePressIde.Lisp
{
    /// <summary>大纲中的一项（当前文件的函数 / 命令 / 顶层 form）。</summary>
    public sealed class LispOutlineItem
    {
        public string Name;
        public int Line;
        public bool IsCommand;
        public string KindText { get { return IsCommand ? "命令" : "函数"; } }
    }

    /// <summary>
    /// AutoLISP 编辑器服务：光标取符号、大纲、格式化、注释切换。
    /// 逻辑尽量放在这里（纯文本进、结果出），MainWindow 只负责把结果接到 UI。
    /// </summary>
    public static class LispEditorServices
    {
        /// <summary>
        /// 取光标处的符号。AutoLISP 符号允许 - _ : * + = &lt; &gt; / 等字符，
        /// 且命令名形如 c:xxx，所以不能用"字母数字"简单切。
        /// </summary>
        public static string SymbolAt(string text, int offset)
        {
            if (string.IsNullOrEmpty(text) || offset < 0 || offset > text.Length)
            {
                return string.Empty;
            }
            int start = offset;
            while (start > 0 && IsSymbolChar(text[start - 1]))
            {
                start--;
            }
            int end = offset;
            while (end < text.Length && IsSymbolChar(text[end]))
            {
                end++;
            }
            if (end <= start)
            {
                return string.Empty;
            }
            string word = text.Substring(start, end - start).Trim(':', '*');
            // 只取冒号后的部分会丢掉 c: 前缀语义，这里保留完整形式
            if (word.Length == 0)
            {
                return string.Empty;
            }
            return word;
        }

        private static bool IsSymbolChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == ':' || c == '*' || c == '+'
                || c == '=' || c == '<' || c == '>' || c == '/' || c == '?' || c == '!' || c == '.' || c == '$';
        }

        /// <summary>当前文件大纲：优先用语法检查器给出的 defun 列表，失败则退回正则扫 (defun。</summary>
        public static List<LispOutlineItem> Outline(string text)
        {
            var list = new List<LispOutlineItem>();
            if (string.IsNullOrEmpty(text))
            {
                return list;
            }
            try
            {
                LispCheckResult result = LispSyntaxChecker.Check(text);
                if (result != null && result.Functions != null)
                {
                    foreach (LispFunctionInfo fn in result.Functions)
                    {
                        if (string.IsNullOrEmpty(fn.Name))
                        {
                            continue;
                        }
                        list.Add(new LispOutlineItem
                        {
                            Name = fn.Name,
                            Line = fn.Line,
                            IsCommand = fn.IsCommand || fn.Name.StartsWith("c:", StringComparison.OrdinalIgnoreCase)
                        });
                    }
                }
            }
            catch
            {
                // 语法检查器在极端输入下可能抛异常，退回简单扫描
            }
            if (list.Count == 0)
            {
                string[] lines = text.Replace("\r\n", "\n").Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    int idx = line.IndexOf("(defun", StringComparison.OrdinalIgnoreCase);
                    if (idx < 0)
                    {
                        continue;
                    }
                    string rest = line.Substring(idx + 6).TrimStart();
                    int nameEnd = 0;
                    while (nameEnd < rest.Length && IsSymbolChar(rest[nameEnd]))
                    {
                        nameEnd++;
                    }
                    if (nameEnd == 0)
                    {
                        continue;
                    }
                    string name = rest.Substring(0, nameEnd);
                    list.Add(new LispOutlineItem
                    {
                        Name = name,
                        Line = i + 1,
                        IsCommand = name.StartsWith("c:", StringComparison.OrdinalIgnoreCase)
                    });
                }
            }
            return list;
        }

        /// <summary>整篇格式化（Shift+Alt+F）。LispFormatter 保留字符串/注释内容，只重排缩进。</summary>
        public static string Format(string text, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }
            try
            {
                string newLine = text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
                return LispFormatter.Format(text, newLine);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return text;
            }
        }

        /// <summary>
        /// 两种格式化风格（对应 AutoLISP 扩展的 narrow / wide）：
        ///   · narrow：按括号深度缩进 2 空格，最省横向空间；
        ///   · wide  ：参数对齐到开括号后一列，读嵌套调用更直观。
        /// 字符串、行注释、块注释里的内容一律原样保留。
        /// </summary>
        public static string FormatStyled(string text, bool wide, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }
            if (!wide)
            {
                return Format(text, out error);
            }
            try
            {
                string newLine = text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
                string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                var sb = new StringBuilder();
                var stack = new Stack<int>();       // 每层开括号所在列
                bool inBlockComment = false;
                for (int li = 0; li < lines.Length; li++)
                {
                    string raw = lines[li];
                    string trimmed = raw.TrimStart(' ', '\t');
                    if (trimmed.Length == 0)
                    {
                        sb.Append(raw).Append('\n');
                        continue;
                    }
                    if (inBlockComment)
                    {
                        sb.Append(raw).Append('\n');
                        if (trimmed.IndexOf("|#", StringComparison.Ordinal) >= 0)
                        {
                            inBlockComment = false;
                        }
                        continue;
                    }
                    if (trimmed.StartsWith(";", StringComparison.Ordinal))
                    {
                        // 注释跟随当前缩进
                        int indentComment = stack.Count > 0 ? stack.Peek() + 2 : 0;
                        sb.Append(new string(' ', Math.Max(0, indentComment))).Append(trimmed).Append('\n');
                        continue;
                    }

                    int indent = stack.Count > 0 ? stack.Peek() + 2 : 0;
                    // 行首的右括号要先把缩进退回去
                    int closers = 0;
                    while (closers < trimmed.Length && trimmed[closers] == ')')
                    {
                        closers++;
                    }
                    if (closers > 0)
                    {
                        int tempDepth = stack.Count;
                        for (int k = 0; k < closers && tempDepth > 0; k++)
                        {
                            tempDepth--;
                        }
                        indent = tempDepth > 0 ? GetStackValue(stack, tempDepth) + 2 : 0;
                    }
                    sb.Append(new string(' ', Math.Max(0, indent)));

                    // 扫描这一行，更新括号栈（跳过字符串与注释）
                    bool inString = false;
                    int column = indent;
                    for (int ci = 0; ci < trimmed.Length; ci++)
                    {
                        char c = trimmed[ci];
                        if (inString)
                        {
                            if (c == '\\')
                            {
                                ci++;
                                column += 2;
                                continue;
                            }
                            if (c == '"')
                            {
                                inString = false;
                            }
                            column++;
                            continue;
                        }
                        if (c == '"')
                        {
                            inString = true;
                            column++;
                            continue;
                        }
                        if (c == ';')
                        {
                            break;      // 行注释，后面不再有结构
                        }
                        if (c == '(')
                        {
                            stack.Push(column);
                        }
                        else if (c == ')')
                        {
                            if (stack.Count > 0)
                            {
                                stack.Pop();
                            }
                        }
                        column++;
                    }
                    sb.Append(trimmed).Append('\n');
                    if (trimmed.IndexOf("|#", StringComparison.Ordinal) >= 0)
                    {
                        inBlockComment = true;
                    }
                }
                string result = sb.ToString();
                if (result.EndsWith("\n", StringComparison.Ordinal))
                {
                    result = result.Substring(0, result.Length - 1);
                }
                if (newLine == "\r\n")
                {
                    result = result.Replace("\n", "\r\n");
                }
                return result;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return text;
            }
        }

        private static int GetStackValue(Stack<int> stack, int depthFromBottom)
        {
            int index = 0;
            foreach (int value in stack)
            {
                if (index == depthFromBottom - 1)
                {
                    return value;
                }
                index++;
            }
            return 0;
        }

        /// <summary>
        /// 为第 line 行的 (defun 生成文档注释块（对应扩展的 "Generate Documentation"）。
        /// 返回要插入到该行之前的文本；不是 defun 行时返回 null。
        /// </summary>
        public static string BuildDocumentation(string text, int line, out int insertLine)
        {
            insertLine = line;
            if (string.IsNullOrEmpty(text) || line <= 0)
            {
                return null;
            }
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            if (line > lines.Length)
            {
                return null;
            }
            string source = lines[line - 1];
            int idx = source.IndexOf("(defun", StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                return null;
            }
            string rest = source.Substring(idx + 6).Trim();
            int nameEnd = 0;
            while (nameEnd < rest.Length && !char.IsWhiteSpace(rest[nameEnd]) && rest[nameEnd] != '(' && rest[nameEnd] != ')')
            {
                nameEnd++;
            }
            string name = rest.Substring(0, nameEnd);
            if (name.Length == 0)
            {
                return null;
            }

            // 参数列表：/ 之前的形参，/ 之后的局部变量
            var parameters = new List<string>();
            int open = rest.IndexOf('(');
            int close = rest.IndexOf(')', Math.Max(0, open));
            if (open >= 0 && close > open)
            {
                string list = rest.Substring(open + 1, close - open - 1);
                int slash = list.IndexOf('/');
                string paramPart = slash >= 0 ? list.Substring(0, slash) : list;
                foreach (string token in paramPart.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    parameters.Add(token);
                }
            }

            string indent = new string(' ', Math.Max(0, idx));
            var sb = new StringBuilder();
            sb.Append(indent).AppendLine(";;; ------------------------------------------------------------------");
            sb.Append(indent).AppendLine(";;; 函数名：" + name);
            sb.Append(indent).AppendLine(";;; 说  明：（在此填写函数用途）");
            if (parameters.Count == 0)
            {
                sb.Append(indent).AppendLine(";;; 参  数：无");
            }
            else
            {
                for (int i = 0; i < parameters.Count; i++)
                {
                    sb.Append(indent).AppendLine((i == 0 ? ";;; 参  数：" : ";;;         ") + parameters[i] + " - ");
                }
            }
            sb.Append(indent).AppendLine(";;; 返  回：（在此填写返回值）");
            sb.Append(indent).Append(";;; ------------------------------------------------------------------");
            insertLine = line;
            return sb.ToString();
        }

        /// <summary>插入代码区域标记（扩展的 Insert Code Region）。我们的折叠器识别 #region。</summary>
        public static string BuildRegion(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                name = "区域";
            }
            return ";;;#region " + name + "\n\n;;;#endregion " + name;
        }

        /// <summary>行注释切换：LISP 用 ;，C# 用 //。</summary>
        public static string ToggleComment(string text, int selectionStart, int selectionEnd, bool lisp,
            out int newStart, out int newEnd)
        {
            if (lisp)
            {
                return LispFormatter.ToggleLineComments(text, selectionStart, selectionEnd, out newStart, out newEnd);
            }

            newStart = selectionStart;
            newEnd = selectionEnd;
            if (selectionStart < 0) selectionStart = 0;
            if (selectionEnd > text.Length) selectionEnd = text.Length;

            int lineStart = text.LastIndexOf('\n', Math.Max(0, selectionStart - 1)) + 1;
            int lineEnd = text.IndexOf('\n', Math.Min(selectionEnd, text.Length - 1));
            if (lineEnd < 0) lineEnd = text.Length;

            string block = text.Substring(lineStart, lineEnd - lineStart);
            string[] lines = block.Split('\n');
            bool allCommented = true;
            foreach (string line in lines)
            {
                if (line.Trim().Length > 0 && !line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                {
                    allCommented = false;
                    break;
                }
            }
            var sb = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (allCommented)
                {
                    int idx = line.IndexOf("//", StringComparison.Ordinal);
                    if (idx >= 0)
                    {
                        line = line.Remove(idx, 2);
                        if (idx < line.Length && line[idx] == ' ')
                        {
                            line = line.Remove(idx, 1);
                        }
                    }
                }
                else if (line.Trim().Length > 0)
                {
                    int indent = 0;
                    while (indent < line.Length && (line[indent] == ' ' || line[indent] == '\t'))
                    {
                        indent++;
                    }
                    line = line.Insert(indent, "// ");
                }
                if (i > 0)
                {
                    sb.Append('\n');
                }
                sb.Append(line);
            }
            return sb.ToString();
        }

        /// <summary>光标所在行的"纯表达式"文本（求值选中/当前行用）。</summary>
        public static string ExpressionAtLine(string text, int line)
        {
            if (string.IsNullOrEmpty(text) || line <= 0)
            {
                return string.Empty;
            }
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            if (line > lines.Length)
            {
                return string.Empty;
            }
            return lines[line - 1].Trim();
        }
    }
}
