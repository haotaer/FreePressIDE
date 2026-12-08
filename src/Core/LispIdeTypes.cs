using System;
using System.Collections.Generic;
using System.Text;

namespace FreePress.Debugger.Core
{
    public enum LispCompletionKind
    {
        Function = 0,
        BuiltinFunction = 1,
        Command = 2,
        Variable = 3,
        Keyword = 4,
        Snippet = 5
    }

    public sealed class LispCompletionItem
    {
        public string Text { get; set; }
        public string InsertText { get; set; }
        public string Description { get; set; }
        public LispCompletionKind Kind { get; set; }

        /// <summary>true 表示这是代码片段项，插入模板而非普通文本。</summary>
        public bool IsSnippet { get; set; }

        /// <summary>代码片段模板，用 $1、$2 … $0 标记占位符与最终停靠点。</summary>
        public string SnippetTemplate { get; set; }

        public LispCompletionItem()
        {
            Text = string.Empty;
            InsertText = string.Empty;
            Description = string.Empty;
            SnippetTemplate = string.Empty;
            IsSnippet = false;
        }

        public LispCompletionItem(string text, LispCompletionKind kind, string description)
        {
            Text = text ?? string.Empty;
            InsertText = Text;
            Description = description ?? string.Empty;
            Kind = kind;
            SnippetTemplate = string.Empty;
            IsSnippet = false;
        }

        public override string ToString()
        {
            return Text;
        }
    }

    public sealed class LispCompletionContext
    {
        public string Text { get; set; }
        public int Position { get; set; }
        public string Prefix { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }

        public LispCompletionContext()
        {
            Text = string.Empty;
            Prefix = string.Empty;
            Line = 1;
            Column = 1;
        }
    }

    public sealed class LispSymbolEventArgs : EventArgs
    {
        public string SymbolName { get; private set; }

        public LispSymbolEventArgs(string symbolName)
        {
            SymbolName = symbolName ?? string.Empty;
        }
    }

    /// <summary>
    /// 断点动作。与断点事件一起放在 Core，供独立 EXE 的暂停窗口复用。
    /// </summary>
    public enum LispBreakAction
    {
        /// <summary>继续执行到下一个断点。</summary>
        Continue = 0,
        /// <summary>停止整个调试运行。</summary>
        Stop = 1
    }

    /// <summary>断点命中时一个变量的名称与值（值已转成字符串，nil 表示为“未绑定”）。</summary>
    public sealed class LispVariable
    {
        public string Name { get; private set; }
        public string Value { get; private set; }

        public LispVariable(string name, string value)
        {
            Name = name ?? string.Empty;
            Value = value ?? string.Empty;
        }

        public override string ToString()
        {
            return Name + " = " + Value;
        }
    }

    /// <summary>
    /// 断点处的变量快照：把插桩时收集到的“当前作用域变量名”与运行期取值配对。
    ///
    /// AutoLISP 没有运行期内省 API，变量名只能在插桩阶段从词法作用域静态推导出来
    /// （defun 参数、/ 之后的局部变量、foreach 变量），再由插入的代码在运行期取值。
    /// </summary>
    public static class LispVariableSnapshot
    {
        /// <summary>未绑定 / 取不到值时使用的占位文本。</summary>
        public const string UnboundText = "（未绑定）";

        /// <summary>
        /// 解析插桩代码产生的扁平字符串序列：名称、值、名称、值……（值为 nil 表示未绑定）。
        /// </summary>
        public static List<LispVariable> FromFlatList(IList<string> tokens)
        {
            List<LispVariable> variables = new List<LispVariable>();
            if (tokens == null)
            {
                return variables;
            }

            for (int i = 0; i + 1 < tokens.Count; i += 2)
            {
                string name = tokens[i] ?? string.Empty;
                if (name.Length == 0)
                {
                    continue;
                }
                string value = tokens[i + 1];
                variables.Add(new LispVariable(name, string.IsNullOrEmpty(value) ? UnboundText : value));
            }
            return variables;
        }

        /// <summary>生成一行可读的变量表，例如 “a = 1, b = （未绑定）”。</summary>
        public static string FormatLine(IList<LispVariable> variables)
        {
            if (variables == null || variables.Count == 0)
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < variables.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }
                sb.Append(variables[i].ToString());
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// 步进方式。以前”步入/步过/步出”在 LISP 会话里是同一个动作（都只是”再暂停一次”），
    /// 状态栏却分三种播报 —— 等于在骗人。现在解释器按栈深区分：
    ///   步入 = 任意更深的调用也停（进入被调函数体）；
    ///   步过 = 只在”当前层或更浅”停（不进入被调函数）；
    ///   步出 = 只在”更浅”停（跑回调用者）。
    /// </summary>
    public enum LispStepKind
    {
        /// <summary>不是步进（断点命中 / 暂停请求）。</summary>
        None = 0,
        /// <summary>步入。</summary>
        In = 1,
        /// <summary>步过。</summary>
        Over = 2,
        /// <summary>步出。</summary>
        Out = 3
    }

    /// <summary>
    /// 一条带位置的运行期错误。以前解释器只把 "错误: xxx" 当字符串返回，
    /// 编辑器拿不到文件/行号，只能"弹一句红字"，用户还得自己找出错的地方。
    /// 现在每个错误都带着文件、行、列、函数名和调用栈，界面可以直接跳过去。
    /// </summary>
    public sealed class LispRuntimeIssue
    {
        public string FilePath { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public string Message { get; set; }
        public string Function { get; set; }
        public string Stack { get; set; }

        /// <summary>错误分类码，供界面/下游工具筛选（LISP-RUNTIME / LISP-PARSE / LISP-UNBOUND）。</summary>
        public string Code { get; set; }

        public LispRuntimeIssue()
        {
            FilePath = string.Empty;
            Message = string.Empty;
            Function = string.Empty;
            Stack = string.Empty;
            Code = "LISP-RUNTIME";
            Column = 1;
        }

        /// <summary>一行文字：文件:行 消息。</summary>
        public string ToDisplayLine()
        {
            string where = string.IsNullOrEmpty(FilePath)
                ? string.Empty
                : System.IO.Path.GetFileName(FilePath) + (Line > 0 ? ":" + Line : string.Empty) + "  ";
            return where + Message;
        }

        public override string ToString()
        {
            return ToDisplayLine();
        }
    }

    public sealed class LispBreakEventArgs : EventArgs
    {
        public string FilePath { get; private set; }
        public int Line { get; private set; }

        /// <summary>断点处的变量快照（可能为空：顶层表单没有局部作用域）。</summary>
        public List<LispVariable> Variables { get; private set; }

        /// <summary>本次调试会话中已命中的断点次数（1 起）。</summary>
        public int HitCount { get; set; }

        /// <summary>true 表示这次暂停由”单步”触发，而不是断点。</summary>
        public bool IsStep { get; set; }

        /// <summary>触发本次暂停的步进方式（用户下一步想怎么走，回填到 StepKind）。</summary>
        public LispStepKind StepKind { get; set; }

        /// <summary>暂停时的调用栈深度（0 = 顶层表单）。</summary>
        public int Depth { get; set; }

        /// <summary>用户点了”单步”：继续执行，但在下一条语句处立即再次暂停。</summary>
        public bool ContinueWithStep { get; set; }

        /// <summary>最近执行过的语句（含各语句处的变量值），按执行顺序排列。</summary>
        public List<LispTraceRecord> History { get; set; }

        /// <summary>由断点处理器决定：继续或停止。</summary>
        public LispBreakAction Action { get; set; }

        public LispBreakEventArgs(string filePath, int line)
            : this(filePath, line, null)
        {
        }

        public LispBreakEventArgs(string filePath, int line, List<LispVariable> variables)
        {
            FilePath = filePath ?? string.Empty;
            Line = line;
            Variables = variables ?? new List<LispVariable>();
            History = new List<LispTraceRecord>();
        }
    }

    /// <summary>
    /// 一条执行轨迹记录：执行到某一行时，该作用域内可见变量的值。
    /// 由插桩代码在每一行可执行语句前调用 __freelsp_trace 产生，不暂停执行。
    /// </summary>
    public sealed class LispTraceRecord
    {
        public string FilePath { get; private set; }
        public int Line { get; private set; }
        public List<LispVariable> Variables { get; private set; }

        public LispTraceRecord(string filePath, int line, List<LispVariable> variables)
        {
            FilePath = filePath ?? string.Empty;
            Line = line;
            Variables = variables ?? new List<LispVariable>();
        }

        public string Text
        {
            get
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("第 ").Append(Line.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(" 行");
                string variables = LispVariableSnapshot.FormatLine(Variables);
                if (variables.Length > 0)
                {
                    sb.Append("  ").Append(variables);
                }
                return sb.ToString();
            }
        }

        public override string ToString()
        {
            return Text;
        }
    }

    /// <summary>
    /// 编译结果。放在 Core 而不是 AutoCAD 命名空间，是为了让独立 EXE
    /// 不引用 AutoCAD 程序集也能复用它。
    /// </summary>
    public sealed class LispCompileResult
    {
        public bool Success { get; set; }
        public string SourcePath { get; set; }
        public string OutputPath { get; set; }
        public string RawMessage { get; set; }
        public string FriendlyMessage { get; set; }
        public long ElapsedMs { get; set; }
        public bool OutputCreated { get; set; }
        public long OutputSize { get; set; }

        public LispCompileResult()
        {
            SourcePath = string.Empty;
            OutputPath = string.Empty;
            RawMessage = string.Empty;
            FriendlyMessage = string.Empty;
        }

        public string Summary
        {
            get
            {
                if (Success)
                {
                    return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "编译成功：{0}（{1}，{2} ms）。", OutputPath, FormatSize(OutputSize), ElapsedMs);
                }

                return "编译失败：" + FriendlyMessage;
            }
        }

        private static string FormatSize(long size)
        {
            if (size < 1024)
            {
                return size.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 字节";
            }
            if (size < 1024L * 1024L)
            {
                return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} KB", size / 1024.0);
            }
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.00} MB", size / (1024.0 * 1024.0));
        }
    }
}
