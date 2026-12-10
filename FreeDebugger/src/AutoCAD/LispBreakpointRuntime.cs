using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FreePress.Debugger.Core;
// CAD 类型全部走 PlatformUsings.cs 的平台别名（AutoCAD / ZWCAD / GstarCAD），此处不要写死命名空间。

namespace FreePress.Debugger.AutoCAD
{
    /// <summary>
    /// AutoLISP 断点运行时。
    ///
    /// 源码插桩后会出现 (__freelsp_break "文件" 行号 变量表) 与 (__freelsp_trace "文件" 行号 变量表)
    /// 调用，本类把它们注册成 AutoLISP 可见的函数：
    ///   __freelsp_break 命中时同步触发 BreakHit 事件，由 IDE 弹出暂停界面；
    ///   __freelsp_trace 只记录“执行到哪一行、各变量的值”，不暂停，用于回看运行过程。
    /// 调用方不需要了解 C# 侧的任何细节。
    /// </summary>
    public static class LispBreakpointRuntime
    {
        public const string FunctionName = "__freelsp_break";

        /// <summary>执行轨迹回调函数名，必须与插桩器 LispBreakpointInstrumenter.TraceCallName 一致。</summary>
        public const string TraceFunctionName = "__freelsp_trace";

        /// <summary>断点规则注册函数名，必须与插桩器 LispBreakpointInstrumenter.RuleCallName 一致。</summary>
        public const string RuleFunctionName = "__freelsp_rule";

        /// <summary>断点是否启用。未启用时插桩调用直接返回 nil，不影响正常加载速度。</summary>
        public static bool Enabled { get; set; }

        /// <summary>规则：插桩文件开头通过 __freelsp_rule 注册的条件/命中次数/日志配置。</summary>
        private sealed class RuleState
        {
            public LispBreakpointSpec Spec { get; private set; }
            public LispHitCondition.Parsed HitPolicy { get; private set; }

            /// <summary>本次会话中该断点被执行的次数（1 起）。</summary>
            public int Hits { get; set; }

            public RuleState(LispBreakpointSpec spec, LispHitCondition.Parsed hitPolicy)
            {
                Spec = spec;
                HitPolicy = hitPolicy ?? LispHitCondition.Parse(spec.HitCondition);
            }
        }

        private static readonly Dictionary<string, RuleState> _rules =
            new Dictionary<string, RuleState>(StringComparer.OrdinalIgnoreCase);

        private static string NormalizePath(string path)
        {
            return string.IsNullOrEmpty(path) ? string.Empty : path.Replace('\\', '/');
        }

        private static string BuildKey(string filePath, int line)
        {
            return NormalizePath(filePath) + "#" + line.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>是否记录执行轨迹（调试运行时开启，普通加载不开启）。</summary>
        public static bool TraceEnabled { get; set; }

        /// <summary>
        /// 出错是否暂停（异常断点）。
        ///
        /// LISP 报错时程序已经失败、栈正在展开，暂停只是为了**看现场**，不可能再往下执行；
        /// 所以这里的暂停是"事后检查点"，不是断点那种可继续的暂停。
        /// 只在调试会话里生效（Enabled 为 false 时不拦），默认开启。
        /// </summary>
        public static bool BreakOnError { get; set; } = true;

        /// <summary>本次会话因异常暂停过几次。</summary>
        public static int ErrorBreakCount { get; private set; }

        /// <summary>
        /// 用户在异常暂停里选了"停止调试"。置位后，下一次插桩调用直接抛停止标记，
        /// 把运行彻底停下来（异常本身已经无法取消，只能让后续语句不再执行）。
        /// </summary>
        public static bool StopRequested { get; private set; }

        /// <summary>请求停止调试运行。</summary>
        public static void RequestStop()
        {
            StopRequested = true;
        }

        /// <summary>设为 true 后，下一次执行到任意语句会暂停一次，即“单步”。</summary>
        public static bool StepRequested { get; set; }

        /// <summary>内存中保留的执行轨迹条数上限，避免长循环占满内存。</summary>
        private const int MaxTraceRecords = 500;

        private static readonly List<LispTraceRecord> _records = new List<LispTraceRecord>();

        /// <summary>已经上报到编辑器“调试”面板的轨迹条数，用于增量上报，避免重复刷屏。</summary>
        private static int _reported;

        /// <summary>当前内存中的执行轨迹条数。</summary>
        public static int TraceCount
        {
            get { return _records.Count; }
        }

        public static string LastTraceFile { get; private set; }

        public static int LastTraceLine { get; private set; }

        public static List<LispVariable> LastTraceVariables { get; private set; }

        /// <summary>触发断点。处理器在 CAD 主线程同步执行。</summary>
        public static event EventHandler<LispBreakEventArgs> BreakHit;

        /// <summary>最近一次命中的断点。</summary>
        public static string LastHitFile { get; private set; }

        public static int LastHitLine { get; private set; }

        public static int HitCount { get; private set; }

        public static void Reset()
        {
            LastHitFile = string.Empty;
            LastHitLine = 0;
            HitCount = 0;
            StepRequested = false;
            StopRequested = false;
            ErrorBreakCount = 0;
            _records.Clear();
            _reported = 0;
            LastTraceFile = string.Empty;
            LastTraceLine = 0;
            LastTraceVariables = new List<LispVariable>();
            ClearRules();
        }

        /// <summary>清空所有断点规则及其命中计数。</summary>
        public static void ClearRules()
        {
            _rules.Clear();
        }

        /// <summary>当前已注册的规则数量。</summary>
        public static int RuleCount
        {
            get { return _rules.Count; }
        }

        /// <summary>返回每个规则的位置、命中次数与配置，用于调试报告。</summary>
        public static List<string> DescribeRules()
        {
            List<string> list = new List<string>();
            foreach (KeyValuePair<string, RuleState> pair in _rules)
            {
                RuleState rule = pair.Value;
                StringBuilder sb = new StringBuilder();
                sb.Append("行 ").Append(rule.Spec.Line.ToString(CultureInfo.InvariantCulture))
                  .Append("  命中 ").Append(rule.Hits.ToString(CultureInfo.InvariantCulture)).Append(" 次");
                if (rule.Spec.IsLogPoint)
                {
                    sb.Append("  [日志] ").Append(rule.Spec.LogMessage);
                }
                else if (!string.IsNullOrEmpty(rule.Spec.HitCondition))
                {
                    sb.Append("  [命中条件] ").Append(rule.Spec.HitCondition);
                }
                if (!string.IsNullOrEmpty(rule.Spec.Condition))
                {
                    sb.Append("  [条件] ").Append(rule.Spec.Condition);
                }
                list.Add(sb.ToString());
            }
            return list;
        }

        /// <summary>模拟一次断点命中，供自测使用。</summary>
        public static LispBreakAction RaiseBreak(string filePath, int line)
        {
            return RaiseBreak(filePath, line, null, false);
        }

        /// <summary>触发一次断点命中，并记录变量快照。</summary>
        public static LispBreakAction RaiseBreak(string filePath, int line, List<LispVariable> variables)
        {
            return RaiseBreak(filePath, line, variables, false);
        }

        /// <summary>触发一次暂停（断点或单步），并附带最近的执行轨迹。</summary>
        public static LispBreakAction RaiseBreak(
            string filePath, int line, List<LispVariable> variables, bool isStep)
        {
            return RaisePause(filePath, line, variables, isStep, false, null, null);
        }

        /// <summary>
        /// 触发一次「异常暂停」：LISP 已经报错，停在这里是为了看现场。
        ///
        /// 与断点的区别：
        ///   1) 不会"继续执行"——异常已经发生，栈正在展开，暂停只是给用户一个检查点；
        ///   2) 变量/调用栈直接取错误现场的（插桩轨迹的最后一条 + LispFrameRuntime）；
        ///   3) 用户可以选择"停止调试"，该意图通过 <see cref="StopRequested"/> 传递给后续插桩调用。
        /// </summary>
        public static LispBreakAction RaiseErrorBreak(
            string errorMessage, string filePath, int line, List<LispVariable> variables, string stack)
        {
            ErrorBreakCount++;
            LispBreakAction action = RaisePause(
                filePath, line, variables, false, true, errorMessage, stack);
            if (action == LispBreakAction.Stop)
            {
                RequestStop();
            }
            return action;
        }

        /// <summary>断点 / 单步 / 异常暂停的共同实现。</summary>
        private static LispBreakAction RaisePause(
            string filePath, int line, List<LispVariable> variables,
            bool isStep, bool isError, string errorMessage, string stack)
        {
            // 暂停处理器是 IDE/窗口代码，跑在我们的调用栈上；它要是抛异常，
            // 会一路穿到 CAD 的 *error* 处理里。这里兜住，最坏情况就是"没停"。
            try
            {
                return RaisePauseCore(filePath, line, variables, isStep, isError, errorMessage, stack);
            }
            catch (Exception ex)
            {
                LispCrashLog.Write(ex, "断点/异常暂停");
                return LispBreakAction.Continue;
            }
        }

        private static LispBreakAction RaisePauseCore(
            string filePath, int line, List<LispVariable> variables,
            bool isStep, bool isError, string errorMessage, string stack)
        {
            LastHitFile = filePath ?? string.Empty;
            LastHitLine = line;
            HitCount++;

            if (variables == null)
            {
                variables = new List<LispVariable>();
            }

            // 运行记录：写进文件桥，独立编辑器轮询后显示在“调试”面板。
            // 暂停窗口可能出现在 CAD 进程里，这条记录保证变量值不会只存在于弹窗中。
            try
            {
                string summary;
                if (isError)
                {
                    summary = "[异常] " + (errorMessage ?? string.Empty)
                        + "  " + LastHitFile + ":" + line.ToString(CultureInfo.InvariantCulture);
                }
                else
                {
                    summary = (isStep ? "[单步] " : "[断点] ")
                        + LastHitFile + ":" + line.ToString(CultureInfo.InvariantCulture)
                        + "  第 " + HitCount.ToString(CultureInfo.InvariantCulture) + " 次命中";
                }

                if (variables.Count > 0)
                {
                    summary += "  变量: " + LispVariableSnapshot.FormatLine(variables);
                }

                List<LispTraceRecord> recent = RecentTrace(10);
                if (recent.Count > 0)
                {
                    summary += Environment.NewLine + "  最近执行：";
                    for (int i = 0; i < recent.Count; i++)
                    {
                        summary += Environment.NewLine + "    " + recent[i].Text;
                    }
                }
                LispBridge.WriteDebugEvent(summary);
            }
            catch (System.Exception)
            {
                // 记录失败不影响调试流程。
            }

            LispBreakEventArgs args = new LispBreakEventArgs(filePath, line, variables);
            args.HitCount = HitCount;
            args.IsStep = isStep;
            args.IsError = isError;
            args.ErrorMessage = errorMessage ?? string.Empty;
            args.Stack = stack ?? string.Empty;
            args.History = RecentTrace(30);
            EventHandler<LispBreakEventArgs> handler = BreakHit;
            if (handler != null)
            {
                try
                {
                    handler(null, args);
                }
                catch (System.Exception ex)
                {
                    // 暂停界面自己的异常不能把 CAD 的 *error* 处理链也带崩。
                    LispCrashLog.Write(ex, "断点/异常暂停处理器");
                }
            }

            if (isError)
            {
                // 异常暂停的默认动作是"看完就结束这次运行检查"，不主动改 StopRequested，
                // 除非处理器明确要求停止（上面已经处理）。
            }
            return args.Action;
        }

        /// <summary>返回最近 count 条执行轨迹（按执行顺序）。</summary>
        public static List<LispTraceRecord> RecentTrace(int count)
        {
            List<LispTraceRecord> list = new List<LispTraceRecord>();
            if (count <= 0 || _records.Count == 0)
            {
                return list;
            }

            int from = Math.Max(0, _records.Count - count);
            for (int i = from; i < _records.Count; i++)
            {
                list.Add(_records[i]);
            }
            return list;
        }

        /// <summary>用一句话描述最后执行的语句与变量值，供运行期错误报告使用。</summary>
        public static string DescribeLastTrace()
        {
            if (string.IsNullOrEmpty(LastTraceFile) || LastTraceLine <= 0)
            {
                return string.Empty;
            }

            string text = LastTraceFile + ":" + LastTraceLine.ToString(CultureInfo.InvariantCulture);
            string variables = LispVariableSnapshot.FormatLine(LastTraceVariables);
            if (variables.Length > 0)
            {
                text += "  变量: " + variables;
            }
            return text;
        }

        /// <summary>把一条执行轨迹放进内存缓冲；超过上限时丢弃最旧的记录。</summary>
        private static void AppendTrace(string filePath, int line, List<LispVariable> variables)
        {
            LastTraceFile = filePath ?? string.Empty;
            LastTraceLine = line;
            LastTraceVariables = variables ?? new List<LispVariable>();

            _records.Add(new LispTraceRecord(filePath, line, LastTraceVariables));
            if (_records.Count > MaxTraceRecords)
            {
                int removed = _records.Count - MaxTraceRecords;
                _records.RemoveRange(0, removed);
                if (_reported > 0)
                {
                    _reported = Math.Max(0, _reported - removed);
                }
            }
        }

        /// <summary>
        /// 取走上次上报之后新增的执行轨迹（最多 max 条），并推进上报位置。
        /// 编辑器“调试”面板据此显示运行过程中每一行的变量值，且不会重复刷屏。
        /// </summary>
        public static List<LispTraceRecord> TakeUnreportedTrace(int max)
        {
            List<LispTraceRecord> list = new List<LispTraceRecord>();
            if (max <= 0 || _reported >= _records.Count)
            {
                return list;
            }

            int from = Math.Max(_reported, _records.Count - max);
            for (int i = from; i < _records.Count; i++)
            {
                list.Add(_records[i]);
            }
            _reported = _records.Count;
            return list;
        }

        /// <summary>
        /// 把本次调试收集到的完整执行轨迹（每行语句 + 各变量值）写成文本文件。
        /// 返回写入的文件路径；没有轨迹或写入失败时返回空字符串。
        /// </summary>
        public static string ExportTrace(string filePath, string title)
        {
            if (string.IsNullOrEmpty(filePath) || _records.Count == 0)
            {
                return string.Empty;
            }

            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine(string.IsNullOrEmpty(title) ? "FreeDebugger 执行轨迹" : title);
                sb.AppendLine("条数: " + _records.Count.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                sb.AppendLine();
                for (int i = 0; i < _records.Count; i++)
                {
                    sb.AppendLine((i + 1).ToString(CultureInfo.InvariantCulture)
                        + ". " + _records[i].Text);
                }

                string folder = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }
                File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(false));
                return filePath;
            }
            catch (System.Exception)
            {
                return string.Empty;
            }
        }

        [LispFunction(FunctionName)]
        public static ResultBuffer BreakPoint(ResultBuffer args)
        {
            try
            {
                return BreakPointCore(args);
            }
            catch (Exception ex)
            {
                // 「停止调试」是有意为之的错误，必须原样传给 LISP 才能真的停下来。
                if (ex is InvalidOperationException && IsStopMessage(ex.Message))
                {
                    throw;
                }
                LispCrashLog.Write(ex, "断点回调 __freelsp_break");
                return null;
            }
        }

        private static ResultBuffer BreakPointCore(ResultBuffer args)
        {
            if (!Enabled)
            {
                return null;
            }

            // 用户在上一次异常暂停里选了"停止调试"：从这里起不再执行任何插桩语句。
            if (StopRequested)
            {
                throw new InvalidOperationException(StopMarker);
            }

            string filePath;
            int line;
            List<LispVariable> variables;
            bool hasCondition;
            bool conditionValue;
            ParseArguments(args, out filePath, out line, out variables, out hasCondition, out conditionValue);
            LispFrameRuntime.Observe(filePath, line);

            RuleState rule;
            if (_rules.TryGetValue(BuildKey(filePath, line), out rule))
            {
                rule.Hits++;

                // 日志断点：只写一条记录，不暂停。
                if (rule.Spec.IsLogPoint)
                {
                    string message = LispLogMessage.Format(rule.Spec.LogMessage, variables);
                    AppendTrace(filePath, line, variables);
                    WriteRuleLog(filePath, line, rule.Hits, "[日志] " + message, variables);
                    return null;
                }

                // 条件或命中次数未满足：不暂停，但保留执行轨迹，方便解释“为什么没停”。
                bool hitMatched = LispHitCondition.Matches(rule.HitPolicy, rule.Hits);
                bool conditionMatched = !hasCondition || conditionValue;
                if (!hitMatched || !conditionMatched)
                {
                    AppendTrace(filePath, line, variables);
                    WriteRuleLog(filePath, line, rule.Hits,
                        conditionMatched ? "[未命中条件]" : "[命中条件未满足]", variables);
                    return null;
                }

                LispBreakAction ruleAction = RaiseBreak(filePath, line, variables, false);
                if (ruleAction == LispBreakAction.Stop)
                {
                    throw new InvalidOperationException(StopMarker);
                }
                return null;
            }

            // 没有注册规则时（例如由编辑器直接插桩发来的断点），条件也要生效：
            // 第 4 个参数是运行期求值结果，为假就记录轨迹、不暂停。
            if (hasCondition && !conditionValue)
            {
                AppendTrace(filePath, line, variables);
                return null;
            }

            LispBreakAction action = RaiseBreak(filePath, line, variables, false);
            if (action == LispBreakAction.Stop)
            {
                // 在 LISP 里表现为一个错误；调用方的 vl-catch-all-apply 会捕获它，
                // LispLoadService 会把它翻译成“调试已停止”。
                throw new InvalidOperationException(StopMarker);
            }

            return null;
        }

        /// <summary>
        /// 注册一个断点规则。插桩源码在文件开头调用：
        /// (__freelsp_rule "文件" 行 "GE" 目标值 日志标记 "日志消息")
        /// 命中模式：A 每次、E 等于、N 不等于、G 大于、GE 大于等于、L 小于、LE 小于等于、M 每 n 次。
        /// </summary>
        [LispFunction(RuleFunctionName)]
        public static ResultBuffer RulePoint(ResultBuffer args)
        {
            try
            {
                return RulePointCore(args);
            }
            catch (Exception ex)
            {
                LispCrashLog.Write(ex, "断点规则注册 __freelsp_rule");
                return null;
            }
        }

        private static ResultBuffer RulePointCore(ResultBuffer args)
        {
            string filePath;
            int line;
            string mode;
            int target;
            bool logOnly;
            string message;
            ParseRuleArguments(args, out filePath, out line, out mode, out target, out logOnly, out message);
            if (line <= 0)
            {
                return null;
            }

            LispBreakpointSpec spec = new LispBreakpointSpec(line);
            spec.Enabled = true;
            spec.Condition = string.Empty;
            spec.HitCondition = mode.Length == 0 || string.Equals(mode, "A", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : LispHitCondition.ToText(LispHitCondition.FromToken(mode, target));
            spec.LogMessage = logOnly ? message : string.Empty;

            LispHitCondition.Parsed policy = LispHitCondition.FromToken(mode, target);
            _rules[BuildKey(filePath, line)] = new RuleState(spec, policy);
            return null;
        }

        /// <summary>把一次“跳过/日志”记录到文件桥，供 IDE 调试面板显示。</summary>
        private static void WriteRuleLog(
            string filePath, int line, int hits, string tag, List<LispVariable> variables)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append(tag).Append(" ")
                  .Append(filePath).Append(":").Append(line.ToString(CultureInfo.InvariantCulture))
                  .Append("  第 ").Append(hits.ToString(CultureInfo.InvariantCulture)).Append(" 次命中");
                string snapshot = LispVariableSnapshot.FormatLine(variables);
                if (snapshot.Length > 0)
                {
                    sb.Append("  变量: ").Append(snapshot);
                }
                LispBridge.WriteDebugEvent(sb.ToString());
            }
            catch (System.Exception)
            {
                // 记录失败不影响调试流程。
            }
        }

        /// <summary>
        /// 执行轨迹回调：记录当前行与变量值，不暂停。
        /// 若用户请求了“单步”，这里会转成一次暂停（断点事件 + IsStep）。
        /// </summary>
        [LispFunction(TraceFunctionName)]
        public static ResultBuffer TracePoint(ResultBuffer args)
        {
            try
            {
                return TracePointCore(args);
            }
            catch (Exception ex)
            {
                if (ex is InvalidOperationException && IsStopMessage(ex.Message))
                {
                    throw;
                }
                LispCrashLog.Write(ex, "轨迹回调 __freelsp_trace");
                return null;
            }
        }

        private static ResultBuffer TracePointCore(ResultBuffer args)
        {
            if (!Enabled || !TraceEnabled)
            {
                return null;
            }

            // 异常暂停里用户要求停止调试：让这次运行立刻结束。
            if (StopRequested)
            {
                throw new InvalidOperationException(StopMarker);
            }

            string filePath;
            int line;
            List<LispVariable> variables;
            bool hasCondition;
            bool conditionValue;
            ParseArguments(args, out filePath, out line, out variables, out hasCondition, out conditionValue);
            // 先用当前行校正函数调用栈，再记录：报错时就能给出"哪一层、哪一行"。
            LispFrameRuntime.Observe(filePath, line);
            AppendTrace(filePath, line, variables);

            if (StepRequested)
            {
                StepRequested = false;
                LispBreakAction action = RaiseBreak(filePath, line, variables, true);
                if (action == LispBreakAction.Stop)
                {
                    throw new InvalidOperationException(StopMarker);
                }
            }

            return null;
        }

        /// <summary>
        /// 解析插桩调用参数：文件、行号、扁平变量表，以及可选的第四个参数（条件求值结果）。
        /// 变量表必须是最外层列表，条件参数位于列表之后，因此这里按位置解析而不是整体摊平。
        /// </summary>
        private static void ParseArguments(
            ResultBuffer args, out string filePath, out int line, out List<LispVariable> variables,
            out bool hasCondition, out bool conditionValue)
        {
            filePath = string.Empty;
            line = 0;
            variables = new List<LispVariable>();
            hasCondition = false;
            conditionValue = true;

            TypedValue[] values = args == null ? null : args.AsArray();
            if (values == null)
            {
                return;
            }

            if (values.Length >= 1 && values[0].Value != null)
            {
                filePath = Convert.ToString(values[0].Value, CultureInfo.InvariantCulture) ?? string.Empty;
            }
            if (values.Length >= 2 && values[1].Value != null)
            {
                int parsed;
                if (int.TryParse(Convert.ToString(values[1].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    line = parsed;
                }
            }

            int index = 2;
            List<string> tokens = new List<string>();
            if (index < values.Length && values[index].TypeCode == LispListBegin)
            {
                index++;
                int depth = 1;
                for (; index < values.Length; index++)
                {
                    int code = values[index].TypeCode;
                    if (code == LispListBegin)
                    {
                        depth++;
                        continue;
                    }
                    if (code == LispListEnd)
                    {
                        depth--;
                        if (depth == 0)
                        {
                            index++;
                            break;
                        }
                        continue;
                    }

                    object value = values[index].Value;
                    ResultBuffer buffer = value as ResultBuffer;
                    if (buffer != null)
                    {
                        FlattenValues(buffer.AsArray(), 0, tokens);
                        continue;
                    }
                    tokens.Add(value == null
                        ? string.Empty
                        : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty);
                }
            }

            variables = LispVariableSnapshot.FromFlatList(tokens);

            if (index < values.Length)
            {
                hasCondition = true;
                conditionValue = IsTruthy(values[index]);
            }
        }

        /// <summary>解析规则注册参数：文件、行号、命中模式、目标次数、日志标记、日志消息。</summary>
        private static void ParseRuleArguments(
            ResultBuffer args, out string filePath, out int line, out string mode,
            out int target, out bool logOnly, out string message)
        {
            filePath = string.Empty;
            line = 0;
            mode = "A";
            target = 0;
            logOnly = false;
            message = string.Empty;

            TypedValue[] values = args == null ? null : args.AsArray();
            if (values == null)
            {
                return;
            }

            if (values.Length >= 1)
            {
                filePath = ToText(values[0]);
            }
            if (values.Length >= 2)
            {
                int parsed;
                if (int.TryParse(ToText(values[1]), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    line = parsed;
                }
            }
            if (values.Length >= 3)
            {
                mode = ToText(values[2]);
            }
            if (values.Length >= 4)
            {
                int parsed;
                if (int.TryParse(ToText(values[3]), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    target = parsed;
                }
            }
            if (values.Length >= 5)
            {
                logOnly = IsTruthy(values[4]);
            }
            if (values.Length >= 6)
            {
                message = ToText(values[5]);
            }
        }

        private static string ToText(TypedValue value)
        {
            return value.Value == null
                ? string.Empty
                : Convert.ToString(value.Value, CultureInfo.InvariantCulture) ?? string.Empty;
        }

        /// <summary>AutoLISP 真假值判断：nil 与空值视为假，其余（包括符号 T）为真。</summary>
        private static bool IsTruthy(TypedValue value)
        {
            if (value.Value == null)
            {
                return false;
            }
            string text = Convert.ToString(value.Value, CultureInfo.InvariantCulture) ?? string.Empty;
            return text.Length > 0
                && !string.Equals(text, "nil", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>LispDataType.ListBegin / ListEnd 的组码；这两个标记不参与取值。</summary>
        private const int LispListBegin = 5010;
        private const int LispListEnd = 5011;

        /// <summary>
        /// 把插桩代码生成的扁平变量表（名称、值、名称、值……）摊平成字符串列表。
        /// nil 元素没有 Value，按空字符串处理，由 LispVariableSnapshot 显示为“未绑定”。
        /// 列表边界标记（ListBegin/ListEnd）会跳过，否则会把名称与值的配对整体打乱。
        /// </summary>
        private static void FlattenValues(TypedValue[] values, int fromIndex, List<string> output)
        {
            if (values == null || output == null)
            {
                return;
            }

            for (int i = Math.Max(0, fromIndex); i < values.Length; i++)
            {
                int code = values[i].TypeCode;
                if (code == LispListBegin || code == LispListEnd)
                {
                    continue;
                }

                object value = values[i].Value;
                ResultBuffer buffer = value as ResultBuffer;
                if (buffer != null)
                {
                    FlattenValues(buffer.AsArray(), 0, output);
                    continue;
                }

                TypedValue[] nested = value as TypedValue[];
                if (nested != null)
                {
                    FlattenValues(nested, 0, output);
                    continue;
                }

                output.Add(value == null
                    ? string.Empty
                    : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty);
            }
        }

        /// <summary>停止标记，用于在 AutoLISP 错误消息中识别用户主动停止。</summary>
        public const string StopMarker = "FREE_LSP_DEBUG_STOP";

        public static bool IsStopMessage(string message)
        {
            return !string.IsNullOrEmpty(message)
                && message.IndexOf(StopMarker, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
