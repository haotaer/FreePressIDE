using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using FreePress.Debugger.Core;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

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
            HookDocument(e != null ? e.Document : null);
        }

        private static void OnDocumentActivated(object sender, DocumentCollectionEventArgs e)
        {
            HookDocument(e != null ? e.Document : null);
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
            // *error* 已经在同一秒内上报过取消/退出，不再重复报“命令失败”。
            if (IsRecentLispAbort())
            {
                return;
            }

            string name = e != null && !string.IsNullOrEmpty(e.GlobalCommandName) ? e.GlobalCommandName : "未知命令";
            string detail = ReadLispError();
            Raise("命令", "命令失败：" + name + (string.IsNullOrEmpty(detail) ? string.Empty : "；" + detail));
        }

        private static void OnCommandCancelled(object sender, CommandEventArgs e)
        {
            if (IsRecentLispAbort())
            {
                return;
            }

            string name = e != null && !string.IsNullOrEmpty(e.GlobalCommandName) ? e.GlobalCommandName : "未知命令";
            string detail = ReadLispError();
            Raise("命令", "命令被取消：" + name + (string.IsNullOrEmpty(detail) ? string.Empty : "；" + detail));
        }

        private static bool IsRecentLispAbort()
        {
            return (DateTime.UtcNow - _lastLispAbortUtc).TotalSeconds < 2;
        }

        private static string ReadLispError()
        {
            try
            {
                object errno = AcApp.GetSystemVariable("ERRNO");
                int code;
                if (errno != null
                    && int.TryParse(Convert.ToString(errno, CultureInfo.InvariantCulture), out code)
                    && code != 0)
                {
                    return "ERRNO=" + code.ToString(CultureInfo.InvariantCulture);
                }
            }
            catch (Exception)
            {
                // 忽略。
            }
            return string.Empty;
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            Exception exception = e != null ? e.ExceptionObject as Exception : null;
            if (exception == null)
            {
                return;
            }

            Raise(".NET", "未处理异常：" + exception.GetType().Name + ": " + exception.Message);
        }

        /// <summary>供其他 .NET 插件/命令主动上报异常。</summary>
        public static void ReportException(Exception exception, string context)
        {
            if (exception == null)
            {
                return;
            }

            string prefix = string.IsNullOrEmpty(context) ? string.Empty : context + "：";
            Raise(".NET", prefix + exception.GetType().Name + ": " + exception.Message);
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

        private static void Raise(CadErrorEventArgs args)
        {
            if (!_enabled || args == null)
            {
                return;
            }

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

            try
            {
                Document document = AcApp.DocumentManager.MdiActiveDocument;
                if (document != null)
                {
                    document.Editor.WriteMessage("\n[FreeDebugger] " + args.ToText() + "\n");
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
                    args.Source, args.Message, args.FilePath, args.Line, args.Command, args.Stack);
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
    }
}
