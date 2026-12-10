using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using FreePress.Debugger.Core;

namespace FreePress.Debugger.AutoCAD
{
    /// <summary>一条来自 CAD 的错误记录（AutoLISP / .NET / 命令）。</summary>
    public sealed class CadErrorEventArgs : EventArgs
    {
        public string Source { get; set; }
        public string Message { get; set; }
        public string FilePath { get; set; }
        public int Line { get; set; }

        /// <summary>出错时正在执行的命令名（CMDNAMES），可为空。</summary>
        public string Command { get; set; }

        /// <summary>调试期的函数调用栈（最内层在前），没有时为 null。</summary>
        public string Stack { get; set; }

        public CadErrorEventArgs()
        {
            Source = string.Empty;
            Message = string.Empty;
            FilePath = string.Empty;
            Command = string.Empty;
        }

        public string ToText()
        {
            string where = string.IsNullOrEmpty(FilePath)
                ? string.Empty
                : (Line > 0 ? " (" + FilePath + ":" + Line.ToString(CultureInfo.InvariantCulture) + ")" : " (" + FilePath + ")");
            if (!string.IsNullOrEmpty(Command))
            {
                where += " [命令: " + Command + "]";
            }

            string detail = Message ?? string.Empty;
            ErrorExplanation explanation = LispErrorExplainer.Explain(detail);
            if (explanation != null
                && !string.IsNullOrEmpty(explanation.Category)
                && !string.IsNullOrEmpty(explanation.FriendlyMessage)
                && !string.Equals(explanation.FriendlyMessage, detail, StringComparison.Ordinal))
            {
                detail = explanation.FriendlyMessage + "；原始消息：" + detail;
            }

            return "[" + Source + "] " + detail + where;
        }
    }

    /// <summary>
    /// CAD 错误捕获：同一条通道汇总 AutoLISP 错误、命令失败/取消、.NET 未处理异常。
    /// 只有 Enabled 为 true（“调试时捕捉错误并定位”）时才上报。
    /// </summary>
    public static class CadErrorMonitor
    {
        private static readonly Dictionary<Document, bool> _hooked =
            new Dictionary<Document, bool>();

        private static bool _installed;
        private static bool _enabled = true;

        /// <summary>去重用：上一条已上报的错误与时间。</summary>
        private static string _lastSignature = string.Empty;
        private static DateTime _lastRaiseUtc = DateTime.MinValue;

        /// <summary>最近一次由 *error* 上报的取消/退出时间，用于抑制命令级重复上报。</summary>
        private static DateTime _lastLispAbortUtc = DateTime.MinValue;

        /// <summary>上报链重入标记（按线程）：防止"上报出错又触发上报"无限套娃。</summary>
        [ThreadStatic]
        private static bool _reporting;

        /// <summary>捕获到错误时触发。</summary>
        public static event EventHandler<CadErrorEventArgs> ErrorReported;

        public static bool Enabled
        {
            get { return _enabled; }
            set
            {
                _enabled = value;
                if (value)
                {
                    Install();
                }
            }
        }

        public static void Install()
        {
            if (_installed)
            {
                return;
            }

            _installed = true;
            try
            {
                var manager = AcApp.DocumentManager;
                manager.DocumentActivated += OnDocumentActivated;
                manager.DocumentCreated += OnDocumentCreated;
                HookDocument(manager.MdiActiveDocument);
            }
            catch (Exception)
            {
                // CAD 环境不完整时忽略。
            }

            try
            {
                AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            }
            catch (Exception)
            {
                // 忽略。
            }
        }

        private static void OnDocumentCreated(object sender, DocumentCollectionEventArgs e)
        {
            // 这是 CAD 直接回调进来的：异常绝不能逃出去。
            CrashGuard.Run("文档创建回调", delegate
            {
                HookDocument(e != null ? e.Document : null);
            });
        }

        private static void OnDocumentActivated(object sender, DocumentCollectionEventArgs e)
        {
            CrashGuard.Run("文档切换回调", delegate
            {
                HookDocument(e != null ? e.Document : null);
            });
        }

        private static void HookDocument(Document document)
        {
            if (document == null || _hooked.ContainsKey(document))
            {
                return;
            }

            try
            {
                document.CommandFailed += OnCommandFailed;
                document.CommandCancelled += OnCommandCancelled;
                _hooked[document] = true;
            }
            catch (Exception)
            {
                // 某些版本或文档状态不允许订阅。
            }
        }

        private static void OnCommandFailed(object sender, CommandEventArgs e)
        {
            CrashGuard.Run("命令失败回调", delegate
            {
                // *error* 已经在同一秒内上报过取消/退出，不再重复报“命令失败”。
                if (IsRecentLispAbort())
                {
                    return;
                }

                string name = e != null && !string.IsNullOrEmpty(e.GlobalCommandName) ? e.GlobalCommandName : "未知命令";
                string detail = ReadLispError();
                Raise("命令", "命令失败：" + name + (string.IsNullOrEmpty(detail) ? string.Empty : "；" + detail));
            });
        }

        private static void OnCommandCancelled(object sender, CommandEventArgs e)
        {
            CrashGuard.Run("命令取消回调", delegate
            {
                if (IsRecentLispAbort())
                {
                    return;
                }

                string name = e != null && !string.IsNullOrEmpty(e.GlobalCommandName) ? e.GlobalCommandName : "未知命令";
                string detail = ReadLispError();
                Raise("命令", "命令被取消：" + name + (string.IsNullOrEmpty(detail) ? string.Empty : "；" + detail));
            });
        }

        private static bool IsRecentLispAbort()
        {
            return (DateTime.UtcNow - _lastLispAbortUtc).TotalSeconds < 2;
        }

        private static string ReadLispError()
        {
            int code = ReadErrNo();
            return code != 0 ? "ERRNO=" + code.ToString(CultureInfo.InvariantCulture) : string.Empty;
        }

        /// <summary>读系统变量 ERRNO（读不到或非数字返回 0）。</summary>
        private static int ReadErrNo()
        {
            try
            {
                object errno = AcApp.GetSystemVariable("ERRNO");
                int code;
                if (errno != null
                    && int.TryParse(Convert.ToString(errno, CultureInfo.InvariantCulture), out code))
                {
                    return code;
                }
            }
            catch (Exception)
            {
                // 某些 CAD 版本/阶段取不到系统变量。
            }
            return 0;
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            CrashGuard.Run("AppDomain 未处理异常", delegate
            {
                Exception exception = e != null ? e.ExceptionObject as Exception : null;
                if (exception == null)
                {
                    return;
                }

                // 进程级未处理异常：先落盘再上报，CAD 可能马上就结束了。
                LispCrashLog.Write(exception, "AppDomain.UnhandledException"
                    + (e.IsTerminating ? "（进程即将终止）" : string.Empty));
                Raise(BuildExceptionArgs(exception, "未处理异常"));
            });
        }

        /// <summary>供其他 .NET 插件/命令主动上报异常。</summary>
        public static void ReportException(Exception exception, string context)
        {
            if (exception == null)
            {
                return;
            }

            // 命令处理、事件回调里的异常先落一份完整堆栈：
            // 命令行只有一句消息，事后要查是哪一行抛的只能靠这个文件。
            string logPath = LispCrashLog.Write(exception, context);

            // 已经在"上报错误"的过程里：只落日志，不再往下走，避免套娃。
            if (_reporting)
            {
                return;
            }

            CadErrorEventArgs args = BuildExceptionArgs(exception, string.IsNullOrEmpty(context) ? string.Empty : context);
            if (args == null) return;
            if (!string.IsNullOrEmpty(logPath))
            {
                args.Message += "（详情见 " + logPath + "）";
            }
            Raise(args);
        }

        /// <summary>
        /// 把 .NET 异常拆成界面能直接用的字段：类型/消息、内部异常链、完整栈、第一处有 PDB 的源码行。
        /// 以前这里只拼了 Type + Message，插件在 CAD 里崩了只能看到一句话，找不到哪一行。
        /// </summary>
        private static CadErrorEventArgs BuildExceptionArgs(Exception exception, string prefix)
        {
            if (exception == null) return null;
            var args = new CadErrorEventArgs
            {
                Source = ".NET",
                Message = (string.IsNullOrEmpty(prefix) ? string.Empty : prefix + "：")
                    + exception.GetType().Name + ": " + exception.Message
            };

            var inner = new StringBuilder();
            Exception current = exception.InnerException;
            int guard = 0;
            while (current != null && guard++ < 8)
            {
                inner.AppendLine("  " + current.GetType().Name + ": " + current.Message);
                current = current.InnerException;
            }
            if (inner.Length > 0)
            {
                args.Message += "  内部异常：" + inner.ToString().Trim();
            }

            string stack = exception.StackTrace ?? string.Empty;
            args.Stack = stack;
            try
            {
                var trace = new StackTrace(exception, true);
                foreach (StackFrame frame in trace.GetFrames() ?? new StackFrame[0])
                {
                    if (frame == null) continue;
                    string file = frame.GetFileName();
                    int line = frame.GetFileLineNumber();
                    if (!string.IsNullOrEmpty(file) && line > 0)
                    {
                        args.FilePath = file;
                        args.Line = line;
                        break;
                    }
                }
            }
            catch (Exception)
            {
                // 没有 PDB 或栈不可读时保留异常自带的 StackTrace 文本。
            }
            return args;
        }

        /// <summary>上报一条 AutoLISP 运行期错误（由 LISP 侧 *error* 监视器调用）。</summary>
        public static void ReportLispError(string message, string filePath, int line)
        {
            ReportLispError(message, filePath, line, string.Empty);
        }

        /// <summary>上报一条 AutoLISP 运行期错误，并带上出错时正在执行的命令名。</summary>
        public static void ReportLispError(string message, string filePath, int line, string command)
        {
            CadErrorEventArgs args = new CadErrorEventArgs();
            args.Source = "AutoLISP";
            args.Message = message ?? string.Empty;
            args.FilePath = filePath ?? string.Empty;
            args.Line = line;
            args.Command = command ?? string.Empty;

            string lower = args.Message.ToLowerInvariant();
            if (Contains(lower, "cancelled") || Contains(lower, "取消") ||
                Contains(lower, "quit") || Contains(lower, "退出"))
            {
                // 标记为取消/退出，随后 CAD 触发的 CommandFailed/CommandCancelled 不再重复上报。
                _lastLispAbortUtc = DateTime.UtcNow;
            }

            Raise(args);
        }

        private static bool Contains(string haystack, string needle)
        {
            return haystack != null && needle != null && haystack.IndexOf(needle, StringComparison.Ordinal) >= 0;
        }

        private static void Raise(string source, string message)
        {
            CadErrorEventArgs args = new CadErrorEventArgs();
            args.Source = source;
            args.Message = message;
            Raise(args);
        }

        /// <summary>
        /// 上报一条错误。整个上报过程都在兜底里跑：上报本身出错也只是多一条日志，
        /// 不能反过来把 CAD 的 *error* 处理链弄崩。
        /// </summary>
        private static void Raise(CadErrorEventArgs args)
        {
            if (!_enabled || args == null)
            {
                return;
            }

            // 上报链自己再触发上报（CrashGuard → ReportException → Raise）时直接停手。
            if (_reporting)
            {
                return;
            }

            _reporting = true;
            try
            {
                CrashGuard.Run("错误上报", delegate { RaiseCore(args); });
            }
            finally
            {
                _reporting = false;
            }
        }

        private static void RaiseCore(CadErrorEventArgs args)
        {
            // 调试运行时附带“最后执行的语句 + 当时的变量值”：
            // AutoLISP 报错本身没有行号也没有调用栈，这是唯一能还原出错现场的信息。
            if (string.Equals(args.Source, "AutoLISP", StringComparison.OrdinalIgnoreCase)
                && LispBreakpointRuntime.TraceEnabled)
            {
                // AutoLISP 的 *error* 通常不带行号：用插桩轨迹的最后一条还原出错位置，
                // 独立编辑器才能直接跳到出错行（而不是只跳到文件开头）。
                if (args.Line <= 0
                    && !string.IsNullOrEmpty(LispBreakpointRuntime.LastTraceFile)
                    && LispBreakpointRuntime.LastTraceLine > 0)
                {
                    args.FilePath = LispBreakpointRuntime.LastTraceFile;
                    args.Line = LispBreakpointRuntime.LastTraceLine;
                }

                try
                {
                    string last = LispBreakpointRuntime.DescribeLastTrace();
                    if (last.Length > 0
                        && (args.Message ?? string.Empty).IndexOf(last, StringComparison.Ordinal) < 0)
                    {
                        args.Message = (args.Message ?? string.Empty) + "  最后执行: " + last;
                    }

                    // 调用栈：只读取现场，不动帧列表。
                    string stack = LispFrameRuntime.DescribeStack();
                    if (stack.Length > 0)
                    {
                        args.Stack = stack;
                        if (args.Line <= 0)
                        {
                            string stackFile;
                            int stackLine;
                            if (LispFrameRuntime.TryParseFirstLocation(stack, out stackFile, out stackLine))
                            {
                                args.FilePath = stackFile;
                                args.Line = stackLine;
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    // 取轨迹失败不影响错误上报。
                }
            }

            // 去重：同一条消息在 2 秒内重复出现（*error* + 命令级事件、多个监视器）只报一次。
            string signature = (args.Source ?? string.Empty) + "|" + (args.Message ?? string.Empty);
            if (string.Equals(signature, _lastSignature, StringComparison.Ordinal)
                && (DateTime.UtcNow - _lastRaiseUtc).TotalSeconds < 2)
            {
                return;
            }
            _lastSignature = signature;
            _lastRaiseUtc = DateTime.UtcNow;

            // 现场快照：把能拿到的信息一次固化，命令行、文件桥、异常暂停都用同一份。
            CadErrorSnapshot snapshot = BuildSnapshot(args);

            // 异常断点：调试会话里出错就先停一下，把现场交给暂停处理器（IDE 面板）。
            // 注意顺序——先暂停再写命令行，用户看到的第一反馈才是"停在哪一行"。
            if (string.Equals(args.Source, "AutoLISP", StringComparison.OrdinalIgnoreCase)
                && LispBreakpointRuntime.Enabled
                && LispBreakpointRuntime.BreakOnError)
            {
                try
                {
                    LispBreakpointRuntime.RaiseErrorBreak(
                        snapshot.Message, snapshot.FilePath, snapshot.Line,
                        snapshot.Variables, snapshot.Stack);
                }
                catch (Exception ex)
                {
                    // 暂停失败不能影响错误本身的上报。
                    LispCrashLog.Write(ex, "异常暂停");
                }
            }

            try
            {
                Document document = AcApp.DocumentManager.MdiActiveDocument;
                if (document != null)
                {
                    document.Editor.WriteMessage("\n[FreeDebugger] " + args.ToText() + "\n");
                    if (snapshot.HasLocation)
                    {
                        document.Editor.WriteMessage(
                            "  出错现场：变量 " + snapshot.Variables.Count.ToString(CultureInfo.InvariantCulture)
                            + " 个，调用栈 " + (string.IsNullOrEmpty(snapshot.Stack)
                                ? "无"
                                : snapshot.Stack.Replace("\r\n", " | ").Replace("\n", " | "))
                            + "。输入 LSPDBG_ERRINFO 可再查看完整快照。\n");
                    }
                }
            }
            catch (Exception)
            {
                // 命令行输出失败可忽略。
            }

            // 转发给可能独立运行的编辑器：文件桥是跨进程唯一可靠的通道。
            try
            {
                LispBridge.WriteRuntimeError(
                    args.Source, args.Message, args.FilePath, args.Line, args.Command, args.Stack,
                    BuildExtraFields(snapshot));
            }
            catch (Exception)
            {
                // 写文件失败不影响 CAD。
            }

            EventHandler<CadErrorEventArgs> handler = ErrorReported;
            if (handler != null)
            {
                try
                {
                    handler(null, args);
                }
                catch (Exception)
                {
                    // 上报给 IDE 失败时不影响 CAD。
                }
            }
        }

        /// <summary>把 CadErrorEventArgs 补齐成完整快照（分类、变量、轨迹、图纸名、平台、ERRNO）。</summary>
        private static CadErrorSnapshot BuildSnapshot(CadErrorEventArgs args)
        {
            CadErrorSnapshot snapshot = new CadErrorSnapshot();
            snapshot.Source = args.Source ?? string.Empty;
            snapshot.Message = args.Message ?? string.Empty;
            snapshot.FilePath = args.FilePath ?? string.Empty;
            snapshot.Line = args.Line;
            snapshot.Command = args.Command ?? string.Empty;
            snapshot.Stack = args.Stack ?? string.Empty;
            snapshot.ErrNo = ReadErrNo();

            try
            {
                ErrorExplanation explanation = LispErrorExplainer.Explain(snapshot.Message);
                if (explanation != null)
                {
                    snapshot.Category = explanation.Category ?? string.Empty;
                    snapshot.FriendlyMessage = explanation.FriendlyMessage ?? string.Empty;
                    snapshot.Suggestion = explanation.Suggestion ?? string.Empty;
                }
            }
            catch (Exception)
            {
                // 解释失败时保留原始消息即可。
            }

            try
            {
                snapshot.Product = CadPlatform.DisplayName;
            }
            catch (Exception)
            {
                // 平台探测失败不影响上报。
            }

            try
            {
                Document document = AcApp.DocumentManager.MdiActiveDocument;
                if (document != null)
                {
                    snapshot.DocumentName = Path.GetFileName(document.Name ?? string.Empty);
                }
            }
            catch (Exception)
            {
                // 没有文档上下文时留空。
            }

            if (LispBreakpointRuntime.TraceEnabled)
            {
                try
                {
                    snapshot.Variables = LispBreakpointRuntime.LastTraceVariables
                        ?? new List<LispVariable>();
                    snapshot.RecentTrace = LispBreakpointRuntime.RecentTrace(20);
                }
                catch (Exception)
                {
                    // 取不到轨迹就只报位置。
                }
            }

            return CadErrorSnapshot.Record(snapshot);
        }

        /// <summary>文件桥的附加字段（IDE 只认 key=value，未知键会被忽略，老版本也不受影响）。</summary>
        private static string BuildExtraFields(CadErrorSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder();
            AppendField(sb, "category", snapshot.Category);
            AppendField(sb, "friendly", snapshot.FriendlyMessage);
            AppendField(sb, "suggestion", snapshot.Suggestion);
            AppendField(sb, "product", snapshot.Product);
            AppendField(sb, "doc", snapshot.DocumentName);
            if (snapshot.ErrNo != 0)
            {
                AppendField(sb, "errno", snapshot.ErrNo.ToString(CultureInfo.InvariantCulture));
            }

            string variables = LispVariableSnapshot.FormatLine(snapshot.Variables);
            AppendField(sb, "vars", variables);
            return sb.ToString();
        }

        private static void AppendField(StringBuilder sb, string key, string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }
            sb.Append(key).Append('=').Append(value.Replace("\r", " ").Replace("\n", " ")).Append('\n');
        }
    }
}
