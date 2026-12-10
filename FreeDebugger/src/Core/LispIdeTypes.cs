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
    /// 一条带位置的运行期错误（CAD 侧同款定义，桥文件里带上文件/行/列/函数/调用栈，
    /// IDE 收到后直接跳到出错行）。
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

        /// <summary>
        /// true 表示这次暂停是「异常暂停」：LISP 已经报错，暂停是为了看现场，不是执行到了断点。
        /// 异常暂停之后程序不会再继续执行——调用方的表达式已经失败并正在展开调用栈。
        /// </summary>
        public bool IsError { get; set; }

        /// <summary>异常暂停时的错误消息（IsError 为 true 时有效）。</summary>
        public string ErrorMessage { get; set; }

        /// <summary>异常暂停时的函数调用栈文本（最内层在前），可能为空。</summary>
        public string Stack { get; set; }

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
            ErrorMessage = string.Empty;
            Stack = string.Empty;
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
    /// 一个断点的完整定义：行号、条件表达式、命中次数条件、日志消息。
    /// 与 VS Code 的 breakpoint 字段一一对应，供窗口编辑和插桩共用。
    /// </summary>
    public sealed class LispBreakpointSpec
    {
        /// <summary>断点所在行（1 起）。</summary>
        public int Line { get; set; }

        /// <summary>是否启用；停用后仍保留配置但不插桩。</summary>
        public bool Enabled { get; set; }

        /// <summary>条件表达式（AutoLISP），为空表示无条件。</summary>
        public string Condition { get; set; }

        /// <summary>命中次数条件，例如 "5"、">=3"、"&lt;=10"、"%2"；为空表示每次都命中。</summary>
        public string HitCondition { get; set; }

        /// <summary>日志断点消息；非空时命中只记录日志、不暂停。可写 {变量名} 占位符。</summary>
        public string LogMessage { get; set; }

        public LispBreakpointSpec()
        {
            Enabled = true;
            Condition = string.Empty;
            HitCondition = string.Empty;
            LogMessage = string.Empty;
        }

        public LispBreakpointSpec(int line)
            : this()
        {
            Line = line;
        }

        public bool IsLogPoint
        {
            get { return LogMessage != null && LogMessage.Trim().Length > 0; }
        }

        public string ModeText
        {
            get
            {
                if (IsLogPoint)
                {
                    return "日志";
                }
                if (!string.IsNullOrEmpty(Condition) || !string.IsNullOrEmpty(HitCondition))
                {
                    return "条件";
                }
                return "普通";
            }
        }

        public override string ToString()
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "行 {0}（{1}）", Line, ModeText);
        }
    }

    /// <summary>
    /// 命中次数条件的解析与匹配。支持：
    /// 纯数字（等于）、==n、!=n、&gt;n、&gt;=n、&lt;n、&lt;=n、%n（每 n 次命中一次）。
    /// </summary>
    public static class LispHitCondition
    {
        public enum Mode
        {
            Always = 0,
            Equal = 1,
            NotEqual = 2,
            Greater = 3,
            AtLeast = 4,
            Less = 5,
            AtMost = 6,
            Multiple = 7
        }

        public sealed class Parsed
        {
            public Mode Mode { get; set; }
            public int Value { get; set; }

            public Parsed()
            {
                Mode = Mode.Always;
            }

            public bool IsAlways
            {
                get { return Mode == Mode.Always; }
            }
        }

        public static Parsed Parse(string text)
        {
            Parsed parsed = new Parsed();
            string value = (text ?? string.Empty).Trim();
            if (value.Length == 0)
            {
                return parsed;
            }

            Mode mode;
            int cut;
            if (value.StartsWith(">=", StringComparison.Ordinal)) { mode = Mode.AtLeast; cut = 2; }
            else if (value.StartsWith("<=", StringComparison.Ordinal)) { mode = Mode.AtMost; cut = 2; }
            else if (value.StartsWith("==", StringComparison.Ordinal)) { mode = Mode.Equal; cut = 2; }
            else if (value.StartsWith("!=", StringComparison.Ordinal)) { mode = Mode.NotEqual; cut = 2; }
            else if (value.StartsWith(">", StringComparison.Ordinal)) { mode = Mode.Greater; cut = 1; }
            else if (value.StartsWith("<", StringComparison.Ordinal)) { mode = Mode.Less; cut = 1; }
            else if (value.StartsWith("%", StringComparison.Ordinal)) { mode = Mode.Multiple; cut = 1; }
            else { mode = Mode.Equal; cut = 0; }

            int number;
            if (!int.TryParse(value.Substring(cut).Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out number) || number <= 0)
            {
                // 无法解析时退回“每次命中”，避免断点被静默忽略。
                return parsed;
            }

            parsed.Mode = mode;
            parsed.Value = number;
            return parsed;
        }

        /// <summary>当前累计命中次数（1 起）是否满足条件。</summary>
        public static bool Matches(Parsed condition, int hits)
        {
            if (condition == null || condition.IsAlways)
            {
                return true;
            }

            switch (condition.Mode)
            {
                case Mode.Equal: return hits == condition.Value;
                case Mode.NotEqual: return hits != condition.Value;
                case Mode.Greater: return hits > condition.Value;
                case Mode.AtLeast: return hits >= condition.Value;
                case Mode.Less: return hits < condition.Value;
                case Mode.AtMost: return hits <= condition.Value;
                case Mode.Multiple: return condition.Value > 0 && hits % condition.Value == 0;
                default: return true;
            }
        }

        /// <summary>把解析结果转成插桩用的短标记，例如 "GE"、"M"。</summary>
        public static string ToToken(Parsed condition)
        {
            if (condition == null)
            {
                return "A";
            }
            switch (condition.Mode)
            {
                case Mode.Equal: return "E";
                case Mode.NotEqual: return "N";
                case Mode.Greater: return "G";
                case Mode.AtLeast: return "GE";
                case Mode.Less: return "L";
                case Mode.AtMost: return "LE";
                case Mode.Multiple: return "M";
                default: return "A";
            }
        }

        /// <summary>把插桩标记还原成解析结果。</summary>
        public static Parsed FromToken(string token, int value)
        {
            Parsed parsed = new Parsed();
            parsed.Value = value;
            switch ((token ?? string.Empty).Trim().ToUpperInvariant())
            {
                case "E": parsed.Mode = Mode.Equal; break;
                case "N": parsed.Mode = Mode.NotEqual; break;
                case "G": parsed.Mode = Mode.Greater; break;
                case "GE": parsed.Mode = Mode.AtLeast; break;
                case "L": parsed.Mode = Mode.Less; break;
                case "LE": parsed.Mode = Mode.AtMost; break;
                case "M": parsed.Mode = Mode.Multiple; break;
                default:
                    parsed.Mode = Mode.Always;
                    parsed.Value = 0;
                    break;
            }
            return parsed;
        }

        /// <summary>给用户看的说明文字。</summary>
        public static string Describe(string text)
        {
            string value = (text ?? string.Empty).Trim();
            return value.Length == 0 ? "每次命中" : "命中 " + value;
        }

        /// <summary>把解析结果还原成可编辑的条件文本。</summary>
        public static string ToText(Parsed condition)
        {
            if (condition == null || condition.IsAlways)
            {
                return string.Empty;
            }
            switch (condition.Mode)
            {
                case Mode.Equal: return "==" + condition.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                case Mode.NotEqual: return "!=" + condition.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                case Mode.Greater: return ">" + condition.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                case Mode.AtLeast: return ">=" + condition.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                case Mode.Less: return "<" + condition.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                case Mode.AtMost: return "<=" + condition.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                case Mode.Multiple: return "%" + condition.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                default: return string.Empty;
            }
        }
    }

    /// <summary>日志断点消息模板：命中时把 {变量名} 替换成该变量的当前值。</summary>
    public static class LispLogMessage
    {
        public static string Format(string template, IList<LispVariable> variables)
        {
            if (string.IsNullOrEmpty(template))
            {
                return string.Empty;
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder(template);
            if (variables != null)
            {
                for (int i = 0; i < variables.Count; i++)
                {
                    string name = variables[i].Name;
                    if (string.IsNullOrEmpty(name))
                    {
                        continue;
                    }
                    sb.Replace("{" + name + "}", variables[i].Value);
                }
            }
            return sb.ToString();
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
