using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FreePress.Debugger.Core
{
    /// <summary>源码插桩时的一处插入点。</summary>
    public sealed class LispInstrumentInsertion
    {
        public int Offset { get; set; }
        public int Line { get; set; }
        public string Snippet { get; set; }

        /// <summary>
        /// true 表示这是“包裹插入”的右括号：单表达式位置（if 的 then/else）
        /// 需要先插入 (progn (__freelsp_break ...) ，再在表达式末尾补上 )。
        /// </summary>
        public bool IsClosing { get; set; }

        /// <summary>同偏移时的应用顺序：右括号先于下一个插入点。</summary>
        internal int Order { get; set; }

        public LispInstrumentInsertion()
        {
            Snippet = string.Empty;
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "行 {0} @ {1}: {2}", Line, Offset, TextUtil.Truncate(Snippet, 60));
        }
    }

    public sealed class LispInstrumentResult
    {
        /// <summary>插桩后的源码。断点调用是行内插入的，因此行号与原文件完全一致。</summary>
        public string Text { get; set; }
        public string FilePath { get; set; }
        public List<int> RequestedLines { get; private set; }
        /// <summary>确实插入了断点的行。</summary>
        public List<int> InstrumentedLines { get; private set; }
        /// <summary>用户设置了断点但所在行没有可插入位置的行。</summary>
        public List<int> UnresolvedLines { get; private set; }
        public List<LispInstrumentInsertion> Insertions { get; private set; }
        /// <summary>插入了执行轨迹调用的行（不暂停，只记录变量值）。</summary>
        public List<int> TraceLines { get; private set; }

        public LispInstrumentResult()
        {
            Text = string.Empty;
            FilePath = string.Empty;
            RequestedLines = new List<int>();
            InstrumentedLines = new List<int>();
            UnresolvedLines = new List<int>();
            Insertions = new List<LispInstrumentInsertion>();
            TraceLines = new List<int>();
        }

        public int BreakCount { get { return InstrumentedLines.Count; } }

        public bool HasBreakpoints { get { return InstrumentedLines.Count > 0; } }

        public string Summary
        {
            get
            {
                if (RequestedLines.Count == 0)
                {
                    if (TraceLines.Count > 0)
                    {
                        return string.Format(CultureInfo.InvariantCulture,
                            "未设置断点；已插入 {0} 个执行轨迹点（记录每行变量值，可在暂停后单步）。",
                            TraceLines.Count);
                    }
                    return "未设置断点，将按普通方式加载。";
                }

                string trace = TraceLines.Count > 0
                    ? string.Format(CultureInfo.InvariantCulture, "，另有 {0} 个执行轨迹点", TraceLines.Count)
                    : string.Empty;

                if (UnresolvedLines.Count == 0)
                {
                    return string.Format(CultureInfo.InvariantCulture,
                        "已插入 {0} 个断点{1}。", InstrumentedLines.Count, trace);
                }

                return string.Format(CultureInfo.InvariantCulture,
                    "已插入 {0} 个断点{1}，{2} 个断点行的位置无法插入（该行只有表达式片段，不是可执行语句边界）。",
                    InstrumentedLines.Count, trace, UnresolvedLines.Count);
            }
        }
    }

    /// <summary>
    /// 把断点转成 AutoLISP 源码插桩。
    ///
    /// AutoLISP 没有可在解释器内部挂起的能力，可行的做法是：在“语句序列”边界插入
    /// (__freelsp_break "文件" 行号) 调用，由 [LispFunction] 回调暂停到调试器界面。
    ///
    /// 只有本身是“顺序求值”的上下文才是安全的插入点：
    /// 顶层表单、progn 体、defun/defun-q 体、lambda 体、while/repeat 体、
    /// foreach 体、cond 分支的结果体。像 if 的 then/else、setq 的值、普通函数参数
    /// 这些位置不能插入额外的表达式，否则会改变语义。
    ///
    /// 插入的片段不含换行，所以插桩后行号与原文件 1:1 对应，调试器可以直接用原行号。
    /// </summary>
    public static class LispBreakpointInstrumenter
    {
        /// <summary>断点回调函数名，必须与 [LispFunction] 注册的名称一致。</summary>
        public const string BreakCallName = "__freelsp_break";

        /// <summary>执行轨迹回调函数名：不暂停，只记录当前行与变量值。</summary>
        public const string TraceCallName = "__freelsp_trace";

        /// <summary>
        /// 函数入口回调名：执行到函数体时登记“文件/函数/行区间”，
        /// 运行期据此维护调用栈，报错时能给出完整调用链。
        /// </summary>
        public const string FrameCallName = "__freelsp_frame";

        /// <summary>断点规则注册函数名：插桩文件开头把条件/命中次数/日志配置交给运行时。</summary>
        public const string RuleCallName = "__freelsp_rule";

        /// <summary>单次快照最多记录多少个变量，避免大幅拖慢被调试代码。</summary>
        public const int MaxSnapshotVariables = 24;

        /// <summary>一个可插入断点的位置，以及该位置可见的变量名（用于运行期变量快照）。</summary>
        private sealed class BreakTarget
        {
            public LispNode Node { get; private set; }
            public List<string> Variables { get; private set; }

            /// <summary>
            /// true 表示该位置是“单表达式”位置（例如 if 的 then/else）：
            /// 不能直接插入额外的兄弟表达式，必须用 (progn (断点) 原表达式) 包裹。
            /// </summary>
            public bool Wrap { get; private set; }

            public BreakTarget(LispNode node, List<string> variables)
                : this(node, variables, false)
            {
            }

            public BreakTarget(LispNode node, List<string> variables, bool wrap)
            {
                Node = node;
                Variables = variables ?? new List<string>();
                Wrap = wrap;
            }
        }

        /// <summary>一个函数体入口：插桩后用于登记调用栈的一层。</summary>
        private sealed class FramePoint
        {
            public int Offset;
            public int Line;
            public int StartLine;
            public int EndLine;
            public string Name;
        }

        public static LispInstrumentResult Instrument(string text, string filePath, IEnumerable<int> breakpointLines)
        {
            return Instrument(text, filePath, breakpointLines, false);
        }

        /// <summary>
        /// 插桩。traceAllLines 为 true 时，除断点行之外的所有可插入行还会插入
        /// “执行轨迹”调用：不暂停，只把当前行与该行可见变量的值记录下来，
        /// 用于回看运行过程、以及出错时定位最后执行的语句。
        /// </summary>
        public static LispInstrumentResult Instrument(
            string text, string filePath, IEnumerable<int> breakpointLines, bool traceAllLines)
        {
            return Instrument(text, filePath, ToSpecs(breakpointLines), traceAllLines);
        }

        /// <summary>
        /// 使用完整断点定义插桩：条件表达式写在断点调用里由被调试代码自己求值，
        /// 命中次数与日志断点规则在文件开头通过 __freelsp_rule 注册给运行时。
        /// </summary>
        public static LispInstrumentResult Instrument(
            string text, string filePath, IEnumerable<LispBreakpointSpec> breakpoints, bool traceAllLines)
        {
            LispParseResult parse = LispParser.Parse(text ?? string.Empty);
            return InstrumentParsed(parse, filePath, breakpoints, traceAllLines);
        }

        public static LispInstrumentResult InstrumentParsed(
            LispParseResult parse, string filePath, IEnumerable<int> breakpointLines)
        {
            return InstrumentParsed(parse, filePath, breakpointLines, false);
        }

        public static LispInstrumentResult InstrumentParsed(
            LispParseResult parse, string filePath, IEnumerable<int> breakpointLines, bool traceAllLines)
        {
            return InstrumentParsed(parse, filePath, ToSpecs(breakpointLines), traceAllLines);
        }

        public static LispInstrumentResult InstrumentParsed(
            LispParseResult parse, string filePath, IEnumerable<LispBreakpointSpec> breakpoints, bool traceAllLines)
        {
            if (parse == null)
            {
                throw new ArgumentNullException("parse");
            }

            Dictionary<int, LispBreakpointSpec> specs = ToSpecMap(breakpoints);

            LispInstrumentResult result = new LispInstrumentResult();
            result.FilePath = filePath ?? string.Empty;
            result.Text = parse.Text;

            HashSet<int> requested = new HashSet<int>(specs.Keys);
            foreach (int line in requested)
            {
                result.RequestedLines.Add(line);
            }
            result.RequestedLines.Sort();

            if (result.RequestedLines.Count == 0 && !traceAllLines)
            {
                return result;
            }

            List<BreakTarget> targets = new List<BreakTarget>();
            CollectBreakableTargets(parse, targets);

            // 同一行只保留一个插入点，避免一行里连插多个调用。
            // 同一行若有多个候选（顶层表单 + 函数体内的表达式），优先选变量表更完整的那个，
            // 这样断点处能看到真正的局部变量，而不是空的顶层作用域。
            Dictionary<int, BreakTarget> byLine = new Dictionary<int, BreakTarget>();
            for (int i = 0; i < targets.Count; i++)
            {
                BreakTarget target = targets[i];
                LispNode node = target.Node;
                if (node == null || node.Line <= 0)
                {
                    continue;
                }
                if (node.Start < 0 || node.Start > parse.Text.Length)
                {
                    continue;
                }

                BreakTarget existing;
                if (byLine.TryGetValue(node.Line, out existing))
                {
                    // 同一行优先选“不需要包裹”的位置（不改结构），其次选变量表更完整的。
                    if (!existing.Wrap && target.Wrap)
                    {
                        continue;
                    }
                    if (existing.Wrap == target.Wrap && existing.Variables.Count >= target.Variables.Count)
                    {
                        continue;
                    }
                }
                byLine[node.Line] = target;
            }

            HashSet<int> usedLines = new HashSet<int>();

            if (traceAllLines)
            {
                // 调用栈：每个函数体入口先登记一层，运行时靠"当前行是否仍在函数行区间内"出栈。
                // 放在断点之前插入，保证函数入口的断点看到的是本函数的栈帧。
                List<FramePoint> frames = new List<FramePoint>();
                CollectFramePoints(parse, frames);
                for (int i = 0; i < frames.Count; i++)
                {
                    FramePoint frame = frames[i];
                    result.Insertions.Add(new LispInstrumentInsertion
                    {
                        Offset = frame.Offset,
                        Line = frame.Line,
                        Snippet = BuildFrameSnippet(filePath, frame),
                        Order = 0
                    });
                }
            }

            foreach (KeyValuePair<int, BreakTarget> pair in byLine)
            {
                if (!requested.Contains(pair.Key))
                {
                    continue;
                }

                usedLines.Add(pair.Key);
                LispNode node = pair.Value.Node;
                string snippet = BuildSnippet(filePath, pair.Key, pair.Value.Variables, BreakCallName,
                    specs.ContainsKey(pair.Key) ? specs[pair.Key] : null);
                if (pair.Value.Wrap)
                {
                    // 单表达式位置：包裹成 (progn (断点) 原表达式)，返回值语义不变。
                    result.Insertions.Add(new LispInstrumentInsertion
                    {
                        Offset = node.Start,
                        Line = pair.Key,
                        Snippet = "(progn " + snippet,
                        Order = 0
                    });
                    result.Insertions.Add(new LispInstrumentInsertion
                    {
                        Offset = node.End,
                        Line = node.EndLine,
                        Snippet = ")",
                        IsClosing = true,
                        Order = 0
                    });
                }
                else
                {
                    result.Insertions.Add(new LispInstrumentInsertion
                    {
                        Offset = node.Start,
                        Line = pair.Key,
                        Snippet = snippet,
                        Order = 0
                    });
                }
            }

            if (traceAllLines)
            {
                // 执行轨迹：断点行不再重复插轨迹（暂停本身已经记录了变量值）。
                // 单表达式位置（Wrap）不插轨迹：包裹会改动结构，只在用户显式设断点时使用。
                foreach (KeyValuePair<int, BreakTarget> pair in byLine)
                {
                    int line = pair.Key;
                    if (pair.Value.Wrap || usedLines.Contains(line) || requested.Contains(line))
                    {
                        continue;
                    }

                    result.TraceLines.Add(line);
                    result.Insertions.Add(new LispInstrumentInsertion
                    {
                        Offset = pair.Value.Node.Start,
                        Line = line,
                        Snippet = BuildSnippet(filePath, line, pair.Value.Variables, TraceCallName),
                        Order = 0
                    });
                }
                result.TraceLines.Sort();
            }

            // 同一偏移时先放右括号，再放后续插入点，避免 (...))(progn 变成 (...)(...)。
            for (int i = 0; i < result.Insertions.Count; i++)
            {
                result.Insertions[i].Order = i;
            }
            result.Insertions.Sort(delegate(LispInstrumentInsertion a, LispInstrumentInsertion b)
            {
                int byOffset = a.Offset.CompareTo(b.Offset);
                if (byOffset != 0)
                {
                    return byOffset;
                }
                if (a.IsClosing != b.IsClosing)
                {
                    return a.IsClosing ? -1 : 1;
                }
                return a.Order.CompareTo(b.Order);
            });

            for (int i = 0; i < result.Insertions.Count; i++)
            {
                LispInstrumentInsertion insertion = result.Insertions[i];
                if (!insertion.IsClosing && usedLines.Contains(insertion.Line)
                    && !result.InstrumentedLines.Contains(insertion.Line))
                {
                    result.InstrumentedLines.Add(insertion.Line);
                }
            }
            result.InstrumentedLines.Sort();

            for (int i = 0; i < result.RequestedLines.Count; i++)
            {
                int line = result.RequestedLines[i];
                if (!usedLines.Contains(line))
                {
                    result.UnresolvedLines.Add(line);
                }
            }

            if (result.Insertions.Count > 0)
            {
                result.Text = ApplyInsertions(parse.Text, result.Insertions);

                // 规则注册放在文件最前面，且不插入换行，因此原文件的 1:1 行号不变。
                // 运行时据此知道每个断点的命中次数策略与日志消息。
                string rules = BuildRulePreamble(filePath, specs);
                if (rules.Length > 0)
                {
                    result.Text = rules + result.Text;
                }
            }

            return result;
        }

        /// <summary>判断某一行是否有可插入断点的位置。</summary>
        public static bool IsBreakableLine(string text, int line)
        {
            if (line <= 0)
            {
                return false;
            }

            LispParseResult parse = LispParser.Parse(text ?? string.Empty);
            List<BreakTarget> targets = new List<BreakTarget>();
            CollectBreakableTargets(parse, targets);
            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i].Node != null && targets[i].Node.Line == line)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>返回所有可以插入断点的行号。</summary>
        public static IList<int> GetBreakableLines(string text)
        {
            LispParseResult parse = LispParser.Parse(text ?? string.Empty);
            List<BreakTarget> targets = new List<BreakTarget>();
            CollectBreakableTargets(parse, targets);

            List<int> lines = new List<int>();
            HashSet<int> seen = new HashSet<int>();
            for (int i = 0; i < targets.Count; i++)
            {
                int line = targets[i].Node != null ? targets[i].Node.Line : 0;
                if (line > 0 && seen.Add(line))
                {
                    lines.Add(line);
                }
            }
            lines.Sort();
            return lines;
        }

        /// <summary>返回所有可打断点的行号集合，供编辑器绘制实心/空心断点。</summary>
        public static HashSet<int> GetBreakableLineSet(string text)
        {
            HashSet<int> set = new HashSet<int>();
            IList<int> lines = GetBreakableLines(text);
            for (int i = 0; i < lines.Count; i++)
            {
                set.Add(lines[i]);
            }
            return set;
        }

        /// <summary>
        /// 收集所有函数体入口：defun 与 lambda。插桩后每个入口先执行一次栈帧登记，
        /// 运行期就能知道自己正处在哪个函数、这个函数的行范围是多少。
        /// </summary>
        private static void CollectFramePoints(LispParseResult parse, List<FramePoint> frames)
        {
            if (frames == null)
            {
                return;
            }

            HashSet<int> seenOffsets = new HashSet<int>();
            List<LispNode> topLevel = parse.TopLevel;
            for (int i = 0; i < topLevel.Count; i++)
            {
                WalkFrames(topLevel[i], frames, seenOffsets, 0);
            }
        }

        private static void WalkFrames(LispNode node, List<FramePoint> frames, HashSet<int> seenOffsets, int depth)
        {
            if (node == null || !node.IsList || node.Children.Count == 0 || depth > 256)
            {
                return;
            }

            string head = node.Head;
            if (IsQuotedContext(head, node))
            {
                return;
            }

            bool isDefun = string.Equals(head, "defun", StringComparison.OrdinalIgnoreCase);
            bool isLambda = string.Equals(head, "lambda", StringComparison.OrdinalIgnoreCase);
            if (isDefun || isLambda)
            {
                int argumentIndex = isDefun ? 2 : 1;
                int bodyIndex = isDefun ? 3 : 2;
                if (isDefun
                    && (node.Children.Count <= argumentIndex
                        || node.Children[argumentIndex] == null
                        || !node.Children[argumentIndex].IsList))
                {
                    argumentIndex = 1;
                    bodyIndex = 2;
                }

                if (node.Children.Count > bodyIndex)
                {
                    LispNode body = node.Children[bodyIndex];
                    if (body != null)
                    {
                        string name = isDefun
                            ? GetSymbolText(node.Children.Count > 1 ? node.Children[1] : null)
                            : "<lambda>";
                        if (seenOffsets.Add(body.Start))
                        {
                            frames.Add(new FramePoint
                            {
                                Offset = body.Start,
                                Line = body.Line,
                                StartLine = node.Line,
                                EndLine = node.EndLine,
                                Name = name
                            });
                        }
                    }
                }
            }

            for (int i = 1; i < node.Children.Count; i++)
            {
                WalkFrames(node.Children[i], frames, seenOffsets, depth + 1);
            }
        }

        /// <summary>
        /// 栈帧登记调用：(__freelsp_frame "文件" 入口行 "函数名" 函数起始行 函数结束行)。
        /// 行区间用于运行期判断"这一行还在不在本函数里"，从而正确出栈。
        /// </summary>
        private static string BuildFrameSnippet(string filePath, FramePoint frame)
        {
            string path = EscapeLispString(NormalizePath(filePath));
            StringBuilder sb = new StringBuilder();
            sb.Append('(').Append(FrameCallName).Append(" \"").Append(path).Append("\" ");
            sb.Append(frame.Line.ToString(CultureInfo.InvariantCulture)).Append(" \"");
            sb.Append(EscapeLispString(frame.Name)).Append("\" ");
            sb.Append(frame.StartLine.ToString(CultureInfo.InvariantCulture)).Append(' ');
            sb.Append(frame.EndLine.ToString(CultureInfo.InvariantCulture)).Append(") ");
            return sb.ToString();
        }

        private static string BuildSnippet(string filePath, int line, List<string> variables, string functionName)
        {
            return BuildSnippet(filePath, line, variables, functionName, null);
        }

        /// <summary>
        /// 生成一次断点 / 轨迹调用。带条件时追加第 4 个参数：
        /// (__freelsp_break "文件" 行 (list ...) (if 条件 T nil))。
        /// 条件在 CAD 运行时求值，因此可以直接引用断点处的局部变量。
        /// </summary>
        private static string BuildSnippet(
            string filePath, int line, List<string> variables, string functionName, LispBreakpointSpec spec)
        {
            string path = EscapeLispString(NormalizePath(filePath));
            bool withCondition = spec != null && !string.IsNullOrEmpty(spec.Condition)
                && string.Equals(functionName, BreakCallName, StringComparison.Ordinal);

            StringBuilder sb = new StringBuilder();
            sb.Append('(').Append(functionName).Append(" \"").Append(path).Append("\" ");
            sb.Append(line.ToString(CultureInfo.InvariantCulture));
            int count = variables == null
                ? 0
                : Math.Min(variables.Count, MaxSnapshotVariables);
            if (count > 0 || withCondition)
            {
                // 第三个参数是扁平变量表：名称、值、名称、值……；未绑定的变量值是 nil。
                // 变量太多会明显拖慢被调试代码（每行都要取值并转字符串），限制条数。
                // 即使没有变量，带条件时也要保留 (list)，否则第 4 个参数无法定位。
                sb.Append(" (list");
                for (int i = 0; i < count; i++)
                {
                    string name = variables[i];
                    sb.Append(" \"").Append(EscapeLispString(name)).Append("\"");
                    sb.Append(" (if (boundp '").Append(name)
                      .Append(") (vl-prin1-to-string ").Append(name).Append(") nil)");
                }
                sb.Append(')');
            }

            if (withCondition)
            {
                string condition = NormalizeCondition(spec.Condition);
                sb.Append(" (if ").Append(condition).Append(" T nil)");
            }

            sb.Append(") ");
            return sb.ToString();
        }

        /// <summary>
        /// 把用户输入的条件规范成单个表达式：去掉换行注释，外层已带括号时原样使用，
        /// 否则包一层 (progn ...)，这样多语句条件也能求值。
        /// </summary>
        private static string NormalizeCondition(string condition)
        {
            string text = (condition ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                return "T";
            }

            // 去掉行注释，避免多行条件里的注释破坏插桩调用；
            // 单行内出现 ; 时保守保留（字符串里的分号才是常见写法）。
            if (text.IndexOf('\n') >= 0 || text.IndexOf('\r') >= 0)
            {
                StringBuilder sb = new StringBuilder();
                string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string part = lines[i];
                    int comment = part.IndexOf(';');
                    if (comment >= 0)
                    {
                        part = part.Substring(0, comment);
                    }
                    sb.Append(part).Append(' ');
                }
                text = sb.ToString().Trim();
            }

            if (text.Length == 0)
            {
                return "T";
            }

            return text.StartsWith("(", StringComparison.Ordinal) ? text : "(progn " + text + ")";
        }

        /// <summary>把启用的断点定义转换成 行号 → 定义 的映射；同号以最后一个为准。</summary>
        private static Dictionary<int, LispBreakpointSpec> ToSpecMap(IEnumerable<LispBreakpointSpec> breakpoints)
        {
            Dictionary<int, LispBreakpointSpec> map = new Dictionary<int, LispBreakpointSpec>();
            if (breakpoints == null)
            {
                return map;
            }

            foreach (LispBreakpointSpec spec in breakpoints)
            {
                if (spec == null || spec.Line <= 0 || !spec.Enabled)
                {
                    continue;
                }
                map[spec.Line] = spec;
            }
            return map;
        }

        private static IEnumerable<LispBreakpointSpec> ToSpecs(IEnumerable<int> lines)
        {
            List<LispBreakpointSpec> specs = new List<LispBreakpointSpec>();
            if (lines != null)
            {
                foreach (int line in lines)
                {
                    if (line > 0)
                    {
                        specs.Add(new LispBreakpointSpec(line));
                    }
                }
            }
            return specs;
        }

        /// <summary>
        /// 生成插桩文件开头的规则注册调用。每个调用不含换行，保证行号不变。
        /// 参数：文件、行号、命中模式标记、命中目标值、是否日志断点、日志消息。
        /// </summary>
        private static string BuildRulePreamble(string filePath, Dictionary<int, LispBreakpointSpec> specs)
        {
            if (specs == null || specs.Count == 0)
            {
                return string.Empty;
            }

            string path = EscapeLispString(NormalizePath(filePath));
            StringBuilder sb = new StringBuilder();
            List<int> lines = new List<int>(specs.Keys);
            lines.Sort();
            for (int i = 0; i < lines.Count; i++)
            {
                LispBreakpointSpec spec = specs[lines[i]];
                LispHitCondition.Parsed hit = LispHitCondition.Parse(spec.HitCondition);
                sb.Append('(').Append(RuleCallName).Append(" \"")
                  .Append(path).Append("\" ")
                  .Append(spec.Line.ToString(CultureInfo.InvariantCulture)).Append(" \"")
                  .Append(LispHitCondition.ToToken(hit)).Append("\" ")
                  .Append(hit.Value.ToString(CultureInfo.InvariantCulture)).Append(" ")
                  .Append(spec.IsLogPoint ? "T" : "nil").Append(" \"")
                  .Append(EscapeLispString(spec.LogMessage ?? string.Empty)).Append("\")");
            }
            return sb.ToString();
        }

        private static string NormalizePath(string path)
        {
            return string.IsNullOrEmpty(path) ? string.Empty : path.Replace('\\', '/');
        }

        private static string EscapeLispString(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder(value.Length + 4);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '"' || c == '\\')
                {
                    sb.Append('\\');
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static string ApplyInsertions(string text, List<LispInstrumentInsertion> insertions)
        {
            StringBuilder sb = new StringBuilder(text.Length + insertions.Count * 40);
            int cursor = 0;
            for (int i = 0; i < insertions.Count; i++)
            {
                LispInstrumentInsertion insertion = insertions[i];
                int offset = Math.Max(cursor, Math.Min(insertion.Offset, text.Length));
                if (offset > cursor)
                {
                    sb.Append(text, cursor, offset - cursor);
                    cursor = offset;
                }
                sb.Append(insertion.Snippet);
            }

            if (cursor < text.Length)
            {
                sb.Append(text, cursor, text.Length - cursor);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 收集所有安全的插入点：顺序求值上下文中的每个表达式。
        /// 每个插入点同时带上“此处可见的变量名”，供运行期做变量快照。
        /// </summary>
        private static void CollectBreakableTargets(LispParseResult parse, List<BreakTarget> targets)
        {
            List<LispNode> topLevel = parse.TopLevel;
            for (int i = 0; i < topLevel.Count; i++)
            {
                targets.Add(new BreakTarget(topLevel[i], new List<string>()));
            }

            for (int i = 0; i < topLevel.Count; i++)
            {
                Walk(topLevel[i], targets, 0, new List<string>());
            }
        }

        private static void Walk(LispNode node, List<BreakTarget> targets, int depth, List<string> scope)
        {
            if (node == null || !node.IsList || node.Children.Count == 0 || depth > 256)
            {
                return;
            }

            string head = node.Head;

            if (IsQuotedContext(head, node))
            {
                return;
            }

            if (string.Equals(head, "defun", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(head, "defun-q", StringComparison.OrdinalIgnoreCase))
            {
                // defun 的形态是 (defun 名称 (参数 / 局部变量) 表达式...)，
                // 参数表在索引 2、函数体从索引 3 开始。
                int argumentIndex = 2;
                int bodyIndex = 3;
                if (node.Children.Count <= argumentIndex
                    || node.Children[argumentIndex] == null
                    || !node.Children[argumentIndex].IsList)
                {
                    // 少数写法把参数表省略/写成一个符号，退回到索引 1、2。
                    argumentIndex = 1;
                    bodyIndex = 2;
                }

                // 函数体是新的作用域：参数 + “/” 之后的局部变量。
                List<string> inner = BuildScope(node, argumentIndex, null);
                AddBodyTargets(node, bodyIndex, targets, inner);
                for (int i = 1; i < node.Children.Count; i++)
                {
                    if (i == argumentIndex)
                    {
                        continue;
                    }
                    Walk(node.Children[i], targets, depth + 1, inner);
                }
                return;
            }

            if (string.Equals(head, "lambda", StringComparison.OrdinalIgnoreCase))
            {
                // lambda 在外层函数体内求值时，外层局部变量仍然可见（AutoLISP 动态作用域）。
                List<string> inner = BuildScope(node, 1, scope);
                AddBodyTargets(node, 2, targets, inner);
                for (int i = 1; i < node.Children.Count; i++)
                {
                    Walk(node.Children[i], targets, depth + 1, inner);
                }
                return;
            }

            if (string.Equals(head, "progn", StringComparison.OrdinalIgnoreCase))
            {
                AddBodyTargets(node, 1, targets, scope);
                for (int i = 1; i < node.Children.Count; i++)
                {
                    Walk(node.Children[i], targets, depth + 1, scope);
                }
                return;
            }

            if (string.Equals(head, "while", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(head, "repeat", StringComparison.OrdinalIgnoreCase))
            {
                AddBodyTargets(node, 2, targets, scope);
                for (int i = 1; i < node.Children.Count; i++)
                {
                    Walk(node.Children[i], targets, depth + 1, scope);
                }
                return;
            }

            if (string.Equals(head, "when", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(head, "unless", StringComparison.OrdinalIgnoreCase))
            {
                // (when 条件 表达式...) 的表达式部分是顺序求值，可以直接插入。
                AddBodyTargets(node, 2, targets, scope);
                for (int i = 1; i < node.Children.Count; i++)
                {
                    Walk(node.Children[i], targets, depth + 1, scope);
                }
                return;
            }

            if (string.Equals(head, "if", StringComparison.OrdinalIgnoreCase))
            {
                // (if 条件 then [else])：then/else 都是“单表达式”位置，不能加兄弟表达式，
                // 因此标记为 Wrap，插桩时用 (progn (断点) 原表达式) 包裹。
                for (int i = 2; i < node.Children.Count && i <= 3; i++)
                {
                    LispNode branch = node.Children[i];
                    if (branch != null)
                    {
                        targets.Add(new BreakTarget(branch, scope, true));
                    }
                }
                for (int i = 1; i < node.Children.Count; i++)
                {
                    Walk(node.Children[i], targets, depth + 1, scope);
                }
                return;
            }

            if (string.Equals(head, "foreach", StringComparison.OrdinalIgnoreCase))
            {
                // foreach 的循环变量只在循环体内可见。
                List<string> inner = new List<string>(scope);
                string variable = GetSymbolText(node.Children.Count > 1 ? node.Children[1] : null);
                if (variable.Length > 0)
                {
                    inner.Add(variable);
                }
                AddBodyTargets(node, 3, targets, inner);
                for (int i = 1; i < node.Children.Count; i++)
                {
                    Walk(node.Children[i], targets, depth + 1, inner);
                }
                return;
            }

            if (string.Equals(head, "cond", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 1; i < node.Children.Count; i++)
                {
                    LispNode clause = node.Children[i];
                    if (clause != null && clause.IsList)
                    {
                        // (cond ((test) result1 result2 ...) ...) -> 结果体从索引 1 开始。
                        AddBodyTargets(clause, 1, targets, scope);
                    }
                    Walk(clause, targets, depth + 1, scope);
                }
                return;
            }

            for (int i = 0; i < node.Children.Count; i++)
            {
                Walk(node.Children[i], targets, depth + 1, scope);
            }
        }

        /// <summary>
        /// 从 defun / lambda 的参数表推导作用域：先收集参数，再收集 “/” 之后的局部变量。
        /// inherited 不为 null 时把它作为外层可见变量（lambda 使用）。
        /// </summary>
        private static List<string> BuildScope(LispNode node, int argumentIndex, List<string> inherited)
        {
            List<string> scope = inherited == null ? new List<string>() : new List<string>(inherited);
            if (node == null || node.Children.Count <= argumentIndex)
            {
                return scope;
            }

            LispNode arguments = node.Children[argumentIndex];
            if (arguments == null || !arguments.IsList)
            {
                return scope;
            }

            for (int i = 0; i < arguments.Children.Count; i++)
            {
                LispNode child = arguments.Children[i];
                string name = GetSymbolText(child);
                if (name.Length == 0 || name == "/")
                {
                    continue;
                }
                if (!scope.Contains(name))
                {
                    scope.Add(name);
                }
            }
            return scope;
        }

        /// <summary>取节点里的符号名；非符号节点返回空字符串。</summary>
        private static string GetSymbolText(LispNode node)
        {
            if (node == null || !node.IsAtom || node.Quoted)
            {
                return string.Empty;
            }
            return node.Atom ?? string.Empty;
        }

        private static void AddBodyTargets(LispNode node, int fromIndex, List<BreakTarget> targets, List<string> scope)
        {
            for (int i = fromIndex; i < node.Children.Count; i++)
            {
                LispNode child = node.Children[i];
                if (child != null)
                {
                    targets.Add(new BreakTarget(child, scope));
                }
            }
        }

        private static bool IsQuotedContext(string head, LispNode node)
        {
            if (node.Quoted)
            {
                return true;
            }

            if (string.Equals(head, "quote", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(head, "function", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // (cond ...) 之外的数据型列表（例如 '(a b) 的参数）无需处理。
            return false;
        }
    }
}
