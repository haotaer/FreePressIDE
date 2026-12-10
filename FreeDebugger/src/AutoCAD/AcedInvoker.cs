using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace FreePress.Debugger.AutoCAD
{
    public sealed class AcedInvokeException : Exception
    {
        public int Status { get; private set; }

        /// <summary>本次调用的简述（函数名或表达式片段），用于定位是哪一步失败。</summary>
        public string Call { get; private set; }

        public AcedInvokeException(int status)
            : this(status, string.Empty)
        {
        }

        public AcedInvokeException(int status, string call)
            : this(status, call, string.Empty)
        {
        }

        public AcedInvokeException(int status, string call, string detail)
            : base(BuildMessage(status, call, detail))
        {
            Status = status;
            Call = call ?? string.Empty;
            Detail = detail ?? string.Empty;
        }

        /// <summary>附加诊断信息（例如多次尝试各自的失败原因）。</summary>
        public string Detail { get; private set; }

        private static string BuildMessage(int status, string call, string detail)
        {
            string statusText = status.ToString(CultureInfo.InvariantCulture) + " (" + DescribeStatus(status) + ")";
            string head = string.IsNullOrEmpty(call)
                ? "acedInvoke 返回状态 " + statusText
                : "acedInvoke 调用 " + call + " 返回状态 " + statusText;
            if (!string.IsNullOrEmpty(detail))
            {
                head += "；尝试记录：" + detail;
            }
            return head;
        }

        private static string DescribeStatus(int status)
        {
            switch (status)
            {
                case 5100: return "RTNORM";
                case 5000: return "RTNONE";
                case -5001: return "RTERROR（LISP 表达式求值出错）";
                default:
                    return status < 0 ? "RTERROR" : "未知状态";
            }
        }
    }

    /// <summary>
    /// 通过 CAD 内核模块导出的 acedInvoke 调用 AutoLISP 表达式。
    /// AutoCAD 在 accore.dll / acad.exe 上导出，中望 / 浩辰沿用同一套 ARX 接口
    /// （模块名见 CadPlatform.InvokeModules，找不到时兜底枚举全部已加载模块）。
    /// 必须在 CAD 主线程、命令上下文中调用。
    /// </summary>
    public static class AcedInvoker
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int AcedInvokeDelegate(IntPtr resultBuffer, out IntPtr result);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string moduleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string procName);

        private static AcedInvokeDelegate _invoke;
        private static bool _initialized;
        private static string _unavailableReason = string.Empty;
        private static string _channelName = string.Empty;

        /// <summary>是否具备 acedInvoke 原生通道（能直接拿到返回值）。</summary>
        public static bool IsDirectAvailable
        {
            get
            {
                EnsureInitialized();
                return _invoke != null;
            }
        }

        /// <summary>
        /// 能不能求值。有 acedInvoke 走原生通道；没有则走命令行 + 结果回写通道
        /// （中望 / 浩辰常见情况），只要当前有活动文档就仍然可用。
        /// </summary>
        public static bool IsAvailable
        {
            get
            {
                EnsureInitialized();
                if (_invoke != null)
                {
                    return true;
                }
                return HasActiveDocument();
            }
        }

        /// <summary>当前实际使用的求值通道，给日志 / 命令行提示用。</summary>
        public static string ChannelName
        {
            get
            {
                EnsureInitialized();
                if (_invoke != null)
                {
                    return _channelName;
                }
                return HasActiveDocument() ? "命令通道（Editor.Command + 结果回写）" : "无";
            }
        }

        public static string UnavailableReason
        {
            get
            {
                EnsureInitialized();
                if (_invoke != null || HasActiveDocument())
                {
                    return string.Empty;
                }
                return string.IsNullOrEmpty(_unavailableReason)
                    ? "没有活动文档，无法执行 AutoLISP。"
                    : _unavailableReason;
            }
        }

        private static bool HasActiveDocument()
        {
            try
            {
                return AcApp.DocumentManager.MdiActiveDocument != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 直接调用一个 AutoLISP 函数：第一个 resbuf 是函数名，后续 resbuf 是字符串参数。
        /// 这是 acedInvoke 的原生用法，不需要把参数拼进表达式里，也不受表达式长度限制。
        /// 只有原生通道能用；没有 acedInvoke 的 CAD 上请改用 EvalCatch / LoadFile。
        /// </summary>
        public static string InvokeFunction(string functionName, params string[] arguments)
        {
            EnsureInitialized();
            if (_invoke == null)
            {
                throw new InvalidOperationException(
                    "本 CAD 没有可用的 acedInvoke 导出（当前通道：" + ChannelName + "），不能按 resbuf 直接调函数。");
            }

            ResultBuffer args = new ResultBuffer();
            try
            {
                args.Add(new TypedValue(5005, functionName));
                if (arguments != null)
                {
                    for (int i = 0; i < arguments.Length; i++)
                    {
                        args.Add(new TypedValue(5005, arguments[i] ?? string.Empty));
                    }
                }

                string text = InvokeResult(args, functionName);
                return "OK|" + (string.IsNullOrEmpty(text) ? "nil" : text);
            }
            finally
            {
                ((IDisposable)args).Dispose();
            }
        }

        public static string EvalCatch(string code)
        {
            string expression = BuildCatchExpression(code);
            return Evaluate(expression, "eval");
        }

        public static string LoadFile(string path)
        {
            List<string> failures = new List<string>();

            // 1) 首选：把 load 当成外部函数直接调用，路径作为 resbuf 参数传入。
            //    这样既不需要在 LISP 字符串里转义路径，也不会因为表达式过长而失败。
            try
            {
                return InvokeFunction("load", path);
            }
            catch (AcedInvokeException ex)
            {
                failures.Add("直接调用 load：" + ex.Message);
            }
            catch (Exception ex)
            {
                failures.Add("直接调用 load：" + ex.Message);
            }

            string expression = "(load " + ToLispString(path) + ")";

            // 2) 其次：用 vl-catch-all-apply 包一层，这样文件内部报错时能拿到 AutoLISP 的原始错误消息。
            try
            {
                return EvalCatch(expression);
            }
            catch (Exception ex)
            {
                failures.Add("eval 包裹 load：" + ex.Message);
            }

            // 3) 最后：最朴素的形式，与在命令行输入 (load "路径") 完全一致。
            try
            {
                return Evaluate(expression, "eval");
            }
            catch (Exception ex)
            {
                failures.Add("eval 直接 load：" + ex.Message);
            }

            // 4) 通道探针：调用一个必然存在的内置函数，判断是“调用通道不通”还是“文件本身报错”。
            try
            {
                InvokeFunction("princ", "FreeDebugger probe");
                failures.Add("通道探针 princ：OK（说明 acedInvoke 通道正常，失败原因在 load 的文件内容）");
            }
            catch (Exception ex)
            {
                failures.Add("通道探针 princ：" + ex.Message);
            }

            throw new AcedInvokeException(-5001, "(load \"" + path + "\")", string.Join("\r\n", failures.ToArray()));
        }

        public static string EvalForm(string formText)
        {
            return EvalCatch(formText);
        }

        public static string ToLispString(string value)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append('"');
            if (value != null)
            {
                for (int i = 0; i < value.Length; i++)
                {
                    char c = value[i];
                    switch (c)
                    {
                        case '\\':
                            sb.Append("\\\\");
                            break;
                        case '"':
                            sb.Append("\\\"");
                            break;
                        case '\r':
                            sb.Append("\\r");
                            break;
                        case '\n':
                            sb.Append("\\n");
                            break;
                        case '\t':
                            sb.Append("\\t");
                            break;
                        default:
                            sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        private static string BuildCatchExpression(string code)
        {
            // 用 vl-catch-all-apply 包住表达式，保证错误消息可以通过 acedInvoke 返回，
            // 而不是变成 AutoCAD 命令行上的一个错误状态。
            // 返回值格式化也单独再包一层：像 (load ...) 这种返回实体名/选择集等
            // 无法打印的对象时，vl-princ-to-string 会报错，若暴露在外层会让整个
            // acedInvoke 调用直接变成 RTERROR(-5001)。
            return
                "(progn " +
                "(setq __FreeDebugger_result__ (vl-catch-all-apply '(lambda () " + code + ") (list))) " +
                "(if (vl-catch-all-error-p __FreeDebugger_result__) " +
                "(strcat \"ERR|\" (vl-catch-all-error-message __FreeDebugger_result__)) " +
                "(progn " +
                "(setq __FreeDebugger_text__ (vl-catch-all-apply " +
                "'(lambda (v) (cond ((null v) \"nil\") ((listp v) \"<list>\") " +
                "(T (vl-princ-to-string v)))) (list __FreeDebugger_result__))) " +
                "(if (vl-catch-all-error-p __FreeDebugger_text__) " +
                "\"OK|done\" (strcat \"OK|\" __FreeDebugger_text__)))))";
        }

        /// <summary>
        /// 统一的求值入口：有 acedInvoke 就走原生通道，否则走命令行 + 结果回写通道。
        /// 两条通道的返回协议一致：成功 "OK|文本"，LISP 报错 "ERR|消息"。
        /// </summary>
        private static string Evaluate(string expression, string call)
        {
            EnsureInitialized();
            if (_invoke != null)
            {
                return InvokeExpression(expression, call);
            }

            try
            {
                return LispCommandChannel.Run(expression);
            }
            catch (AcedInvokeException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new AcedInvokeException(-5001, call + " " + Shorten(expression), ex.Message);
            }
        }

        private static string InvokeExpression(string expression, string call)
        {
            ResultBuffer args = new ResultBuffer();
            try
            {
                args.Add(new TypedValue(5005, "eval"));
                args.Add(new TypedValue(5005, expression));
                return InvokeResult(args, call + " " + Shorten(expression));
            }
            finally
            {
                ((IDisposable)args).Dispose();
            }
        }

        /// <summary>执行已经构造好的 resbuf；status 不是 RTNORM 时抛出带原始状态码的异常。</summary>
        private static string InvokeResult(ResultBuffer args, string call)
        {
            IntPtr result = IntPtr.Zero;
            int status = _invoke(((DisposableWrapper)args).UnmanagedObject, out result);
            if (status != 5100 && status != 5000)
            {
                throw new AcedInvokeException(status, call);
            }

            if (result == IntPtr.Zero)
            {
                return string.Empty;
            }

            ResultBuffer resultBuffer = ResultBuffer.Create(result, true);
            try
            {
                TypedValue[] values = resultBuffer.AsArray();
                if (values == null || values.Length == 0)
                {
                    return string.Empty;
                }

                object value = values[0].Value;
                if (value == null)
                {
                    return string.Empty;
                }

                string text = value as string;
                if (text == null)
                {
                    text = Convert.ToString(value, CultureInfo.InvariantCulture);
                }
                return text ?? string.Empty;
            }
            finally
            {
                ((IDisposable)resultBuffer).Dispose();
            }
        }

        /// <summary>把表达式压缩成一行并截断，避免错误消息过长。</summary>
        private static string Shorten(string expression)
        {
            string text = (expression ?? string.Empty).Replace("\r", " ").Replace("\n", " ");
            if (text.Length <= 80)
            {
                return text;
            }
            return text.Substring(0, 80) + "...";
        }

        private static bool TryGetExport(IntPtr module, out IntPtr address)
        {
            address = IntPtr.Zero;
            if (module == IntPtr.Zero)
            {
                return false;
            }

            // 导出名按平台候选表逐个试：AutoCAD 是 acedInvoke，
            // 中望 / 浩辰可能换成 zcedInvoke / gcedInvoke 等形式；
            // 32 位构建的 Cdecl 导出有时还带前导下划线。
            string[] names = FreePress.Debugger.Core.CadPlatform.InvokeExports;
            for (int i = 0; i < names.Length; i++)
            {
                address = GetProcAddress(module, names[i]);
                if (address != IntPtr.Zero)
                {
                    _channelName = "acedInvoke 原生通道（" + names[i] + "）";
                    return true;
                }
            }
            return false;
        }

        private static void EnsureInitialized()
        {
            if (_initialized)
            {
                return;
            }

            List<string> tried = new List<string>();

            // 三家 CAD 的内核模块名不同（AutoCAD: accore.dll / acad.exe；
            // 中望/浩辰走各自的 ARX 内核模块），候选表在 CadPlatform 里。
            string[] preferred = FreePress.Debugger.Core.CadPlatform.InvokeModules;
            for (int i = 0; i < preferred.Length; i++)
            {
                IntPtr handle = GetModuleHandle(preferred[i]);
                if (handle == IntPtr.Zero)
                {
                    continue;
                }

                tried.Add(preferred[i]);
                IntPtr address;
                if (TryGetExport(handle, out address))
                {
                    _invoke = (AcedInvokeDelegate)Marshal.GetDelegateForFunctionPointer(address, typeof(AcedInvokeDelegate));
                    _initialized = true;
                    return;
                }
            }

            // 兜底：把进程里所有已加载模块都查一遍（模块名不可预期的 OEM 版靠这一步）。
            try
            {
                Process process = Process.GetCurrentProcess();
                foreach (ProcessModule module in process.Modules)
                {
                    string name = module.ModuleName ?? string.Empty;
                    bool alreadyTried = false;
                    for (int i = 0; i < preferred.Length; i++)
                    {
                        if (string.Equals(name, preferred[i], StringComparison.OrdinalIgnoreCase))
                        {
                            alreadyTried = true;
                            break;
                        }
                    }
                    if (alreadyTried)
                    {
                        continue;
                    }

                    IntPtr address;
                    if (TryGetExport(module.BaseAddress, out address))
                    {
                        _invoke = (AcedInvokeDelegate)Marshal.GetDelegateForFunctionPointer(address, typeof(AcedInvokeDelegate));
                        _initialized = true;
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                _unavailableReason = "枚举进程模块失败：" + ex.Message;
                _initialized = false;
                return;
            }

            _unavailableReason =
                "当前进程中没有找到 acedInvoke 导出函数（已尝试 "
                + string.Join("、", preferred)
                + (tried.Count > 0 ? "，其中已加载：" + string.Join("、", tried.ToArray()) : string.Empty)
                + "）。请确认本插件是在 " + FreePress.Debugger.Core.CadPlatform.DisplayName
                + " 内通过 NETLOAD 加载的，且加载的是对应平台的 DLL。";
            // 不缓存失败：如果第一次调用发生在 accore.dll 尚未加载时，后续加载仍可重试。
            _initialized = false;
        }
    }
}
