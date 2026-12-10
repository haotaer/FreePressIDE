using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FreePress.Debugger.AutoCAD
{
    /// <summary>
    /// LISP → .NET 的结果回写通道。
    ///
    /// 为什么需要它：AutoCAD 可以用 acedInvoke 同步求值并拿到返回值，但实测
    /// 中望 ZWCAD 2026 只在 ZWCAD.exe 里导出 zcedInvoke 的 C++ 修饰名，没有可用的
    /// 平坦导出；浩辰上也未必一致。这些 CAD 上只能走「命令行执行 LISP」这条路，
    /// 而命令行执行是没有返回值的 —— 于是在 LISP 侧把结果甩回 .NET：
    ///
    ///     (FreePress_Capture (progn ... ))      ; LISP 调用本类的 LispFunction
    ///
    /// 本类把文本存进静态字段，AcedInvoker 随后取走。命令上下文里 Editor.Command
    /// 是同步的，所以「写进去 → 立刻取出来」不会串（见 AcedInvoker.EvalViaCommand）。
    /// </summary>
    public static class LispCaptureBridge
    {
        /// <summary>LISP 侧可见的函数名。</summary>
        public const string FunctionName = "FreePress_Capture";

        private static string _last;
        private static DateTime _lastAt = DateTime.MinValue;

        /// <summary>清空上一次的结果，避免把旧值当新值取走。</summary>
        public static void Reset()
        {
            _last = null;
            _lastAt = DateTime.MinValue;
        }

        /// <summary>取走结果。force=true 时即使为空也认为"本轮已经执行过"。</summary>
        public static string Take(out bool captured)
        {
            captured = _lastAt != DateTime.MinValue;
            string text = _last;
            Reset();
            return text;
        }

        [LispFunction(FunctionName)]
        public static ResultBuffer Capture(ResultBuffer args)
        {
            string text = string.Empty;
            try
            {
                TypedValue[] values = args == null ? null : args.AsArray();
                if (values != null && values.Length > 0)
                {
                    text = ToText(values[0]);
                }
            }
            catch (Exception)
            {
                text = string.Empty;
            }

            // 空串与 nil 要区分开：nil 表示求值结果是 nil，空串表示没取到。
            _last = text ?? string.Empty;
            _lastAt = DateTime.UtcNow;

            // 原样返回，LISP 侧 (princ ...) 之类还能接着用。
            var result = new ResultBuffer();
            result.Add(new TypedValue(5005, _last));
            return result;
        }

        private static string ToText(TypedValue value)
        {
            object raw = value.Value;
            if (raw == null)
            {
                return "nil";
            }
            string text = raw as string;
            return text ?? Convert.ToString(raw, System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// 没有 acedInvoke 时的求值通道：把表达式写成临时 .lsp，用 Editor.Command 执行，
    /// 结果经 <see cref="LispCaptureBridge"/> 回写。
    ///
    /// 为什么写文件而不是直接 Editor.Command("(progn ...)")：
    ///   1) 命令行的输入长度有限制，调试器拼出来的表达式经常上千字符；
    ///   2) 表达式里带引号、反斜杠（Windows 路径）时，拼命令行极易被转义吃掉；
    ///   3) 临时文件出错时可以直接打开看原文，排查比命令行回显容易。
    /// </summary>
    internal static class LispCommandChannel
    {
        private static string ScriptFile
        {
            get
            {
                string dir = Path.Combine(Path.GetTempPath(), "FreePress");
                try { Directory.CreateDirectory(dir); } catch { }
                return Path.Combine(dir, "fdbg_eval_" +
                    System.Diagnostics.Process.GetCurrentProcess().Id.ToString(
                        System.Globalization.CultureInfo.InvariantCulture) + ".lsp");
            }
        }

        /// <summary>
        /// 执行一段 LISP（内部已用 vl-catch-all-apply 包裹），返回 "OK|..."/"ERR|..."。
        /// 失败时抛 InvalidOperationException，消息里带原因。
        /// </summary>
        public static string Run(string wrappedExpression)
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                throw new InvalidOperationException("没有活动文档，无法执行 AutoLISP（请先打开一个图形）。");
            }

            string script = ScriptFile;
            // 脚本正文：执行表达式 + 把结果回写。表达式本身已经带 "OK|"/"ERR|" 前缀。
            string body = "(FreePress_Capture " + wrappedExpression + ")" + Environment.NewLine;

            try
            {
                File.WriteAllText(script, body, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("写临时脚本失败：" + ex.Message, ex);
            }

            LispCaptureBridge.Reset();
            try
            {
                // Editor.Command 只有 AutoCAD 有；中望/浩辰退回 SendStringToExecute。
                System.Reflection.MethodInfo commandMethod = document.Editor != null
                    ? document.Editor.GetType().GetMethod("Command", new[] { typeof(string) })
                    : null;
                if (commandMethod != null)
                {
                    commandMethod.Invoke(document.Editor, new object[] { "(load \"" + script.Replace("\\", "/") + "\")" });
                }
                else
                {
                    document.SendStringToExecute("(load \"" + script.Replace("\\", "/") + "\")", true, false, false);
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "命令行执行 AutoLISP 失败：" + ex.Message
                    + "（本 CAD 未提供可用的 acedInvoke，只能走命令行通道）", ex);
            }

            bool captured;
            string text = LispCaptureBridge.Take(out captured);
            if (!captured)
            {
                // 脚本里没有回调到 FreePress_Capture：多半是 (load ...) 本身就没跑起来。
                throw new InvalidOperationException(
                    "AutoLISP 已提交但未取回结果（临时脚本：" + script + "）。"
                    + "常见原因：当前不在命令上下文、或该 CAD 限制了脚本加载。");
            }
            return text ?? string.Empty;
        }
    }
}
