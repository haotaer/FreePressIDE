using System;
using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;

namespace FreePress.LispDebugger.AutoCAD
{
    /// <summary>
    /// LISP 侧 *error* 监视器的回调入口。
    ///
    /// AutoLISP 只有通过 *error* 才能拿到“参数类型错误: stringp nil”“no function definition: XXX”
    /// 这类完整运行期错误消息；vl-catch-all-apply 只能覆盖加载期代码。这里把消息交给
    /// CadErrorMonitor：写 CAD 命令行、通知进程内编辑器、并转发给独立运行的编辑器。
    /// </summary>
    public static class LispRuntimeErrorReporter
    {
        [LispFunction("Free_LspRuntimeError")]
        public static ResultBuffer Report(ResultBuffer args)
        {
            string message = string.Empty;
            string filePath = string.Empty;
            string command = string.Empty;
            int line = 0;

            if (args != null)
            {
                TypedValue[] values = args.AsArray();
                if (values.Length > 0)
                {
                    message = ToText(values[0]);
                }
                if (values.Length > 1)
                {
                    filePath = ToText(values[1]);
                }
                if (values.Length > 2)
                {
                    int.TryParse(ToText(values[2]), NumberStyles.Integer, CultureInfo.InvariantCulture, out line);
                }
                if (values.Length > 3)
                {
                    command = ToText(values[3]);
                }
            }

            if (string.IsNullOrEmpty(message))
            {
                message = "AutoLISP 运行期错误（没有错误消息）";
            }

            try
            {
                CadErrorMonitor.ReportLispError(message, filePath, line, command);
            }
            catch (System.Exception)
            {
                // 上报失败不能影响 AutoCAD 原有的错误处理。
            }

            return null;
        }

        private static string ToText(TypedValue value)
        {
            try
            {
                return Convert.ToString(value.Value, CultureInfo.InvariantCulture) ?? string.Empty;
            }
            catch (System.Exception)
            {
                return string.Empty;
            }
        }
    }
}
