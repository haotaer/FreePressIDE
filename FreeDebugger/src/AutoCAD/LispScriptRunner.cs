using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace FreePress.Debugger.AutoCAD
{
    /// <summary>
    /// 用“脚本文件 + 结果文件”的方式执行 AutoLISP。
    ///
    /// 不依赖 acedInvoke：acedInvoke 只在由 AutoLISP 调用进来的上下文里可用，
    /// 从 .NET 命令/空闲回调里调用时连 (princ) 都会返回 RTERROR(-5001)。
    /// 这里改为把代码写成 .lsp 脚本，由 CAD 命令行执行；脚本自己把结果写进结果文件，
    /// 执行结束后直接读取，因此是同步且可拿到返回值的。
    /// </summary>
    internal static class LispScriptRunner
    {
        /// <summary>脚本执行结果：Message 是 LISP 写出的 OK|… / ERR|… 正文。</summary>
        internal sealed class ScriptResult
        {
            public bool Ok;
            public string Message = string.Empty;

            /// <summary>逐表单模式下的失败表单序号（1 起），0 表示无。</summary>
            public int FailedFormIndex;

            /// <summary>命令被排入队列异步执行（本次拿不到结果），临时脚本需保留。</summary>
            public bool Deferred;
        }

        /// <summary>LISP 字符串字面量：反斜杠统一换成正斜杠，避免二次转义出错。</summary>
        internal static string ToLispString(string value)
        {
            string text = (value ?? string.Empty).Replace('\\', '/');
            return "\"" + text.Replace("\"", "\\\"") + "\"";
        }

        internal static ScriptResult Execute(string id, string script, Encoding encoding)
        {
            return Execute(id, script, encoding, null);
        }

        /// <summary>
        /// 执行脚本。<paramref name="friendlyName"/> 非空时脚本文件会命名为
        /// script_&lt;id&gt;__&lt;friendlyName&gt;.lsp，方便在 AutoCAD 命令行里辨认
        /// "这一行到底在加载哪个源文件"。
        /// </summary>
        internal static ScriptResult Execute(string id, string script, Encoding encoding, string friendlyName)
        {
            ScriptResult result = new ScriptResult();
            if (string.IsNullOrEmpty(id))
            {
                result.Message = "请求 id 为空。";
                return result;
            }

            string scriptPath = LispBridgePaths.ScriptPath(id, friendlyName);
            string resultPath = LispBridgePaths.ResultPath(id);
            try
            {
                LispBridgePaths.EnsureRoot();
                if (File.Exists(resultPath))
                {
                    File.Delete(resultPath);
                }
                File.WriteAllText(scriptPath, script, encoding ?? new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                result.Message = "写入 LISP 脚本失败：" + ex.Message;
                return result;
            }

            string command = "(load " + ToLispString(scriptPath) + ") ";
            bool deferred = false;
            string sendError = SendToCommandLine(command, out deferred);
            if (!string.IsNullOrEmpty(sendError))
            {
                result.Message = sendError;
                result.Deferred = deferred;
                if (!deferred)
                {
                    TryDelete(scriptPath);
                }
                return result;
            }

            try
            {
                string line;
                if (!LispBridgePaths.TryReadScriptResult(id, out line))
                {
                    result.Message = "LISP 脚本已执行，但没有写出结果文件。"
                        + "通常是脚本内有语法错误，请查看 AutoCAD 命令行提示。";
                    return result;
                }

                if (line.StartsWith("OK|", StringComparison.Ordinal))
                {
                    result.Ok = true;
                    result.Message = line.Substring(3);
                    return result;
                }

                if (line.StartsWith("ERR|", StringComparison.Ordinal))
                {
                    string body = line.Substring(4);
                    int bar = body.IndexOf('|');
                    if (bar > 0)
                    {
                        int index;
                        if (int.TryParse(body.Substring(0, bar), NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out index))
                        {
                            result.FailedFormIndex = index;
                            body = body.Substring(bar + 1);
                        }
                    }
                    result.Ok = false;
                    result.Message = body;
                    return result;
                }

                result.Ok = true;
                result.Message = line;
                return result;
            }
            finally
            {
                // 用完即删，避免 %TEMP% 里堆积 script_*.lsp / res_*.txt。
                TryDelete(scriptPath);
                TryDelete(resultPath);
            }
        }

        /// <summary>桥脚本按 CAD 当前的 LISPSYS 编码写盘，保证中文不乱码。</summary>
        internal static Encoding CadScriptEncoding()
        {
            return LispEncodingAdapter.GetScriptEncoding();
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
                // 临时文件删不掉不影响执行结果。
            }
        }

        /// <summary>
        /// 把一行 LISP 交给 CAD 命令行。优先用 COM SendCommand（同步，返回时已执行完），
        /// 失败时退回 SendStringToExecute（异步，无法拿到结果）。
        /// </summary>
        private static string SendToCommandLine(string command, out bool deferred)
        {
            deferred = false;
            try
            {
                // AutoCAD 有 Application.AcadApplication；中望/浩辰不一定有同名属性，
                // 用反射取，取不到再走 SendStringToExecute。
                PropertyInfo acadProperty = typeof(AcApp).GetProperty("AcadApplication",
                    BindingFlags.Public | BindingFlags.Static);
                object acadObject = acadProperty != null ? acadProperty.GetValue(null, null) : null;
                if (acadObject == null)
                {
                    throw new NotSupportedException("当前 CAD 没有 Application.AcadApplication");
                }
                dynamic acad = acadObject;
                dynamic document = acad.ActiveDocument;
                document.SendCommand(command);
                return string.Empty;
            }
            catch (Exception comError)
            {
                try
                {
                    Document document = AcApp.DocumentManager.MdiActiveDocument;
                    if (document == null)
                    {
                        return "当前没有打开的图纸。";
                    }
                    document.SendStringToExecute(command, true, false, false);
                    deferred = true;
                    return "CAD 不接受同步命令执行（" + comError.Message + "），已改为排队执行；"
                        + "这种方式拿不到返回值，请查看 AutoCAD 命令行。";
                }
                catch (Exception ex)
                {
                    return "发送 LISP 命令失败：" + ex.Message;
                }
            }
        }
    }

    /// <summary>
    /// 桥的路径定义。Core 里的 LispBridge 已经有一份，但 AutoCAD 侧需要独立引用，
    /// 这里做薄封装，避免 Core 与 AutoCAD 命名空间的层次混乱。
    /// </summary>
    internal static class LispBridgePaths
    {
        internal static string Root { get { return FreePress.Debugger.Core.LispBridge.RootDirectory; } }

        internal static void EnsureRoot()
        {
            FreePress.Debugger.Core.LispBridge.EnsureRoot();
        }

        internal static string ScriptPath(string id)
        {
            return FreePress.Debugger.Core.LispBridge.ScriptPath(id);
        }

        /// <summary>
        /// 带"可读后缀"的脚本路径：script_&lt;id&gt;__&lt;源文件名&gt;.lsp。
        ///
        /// 为什么需要：桥每次执行都往 %TEMP%\FreeDebugger\bridge 写脚本再 (load ...)，
        /// 于是 AutoCAD 命令行里刷的是一长串 script_20261029041739066_e5352829.lsp ——
        /// 完全看不出这一行到底在加载哪个文件，用户会以为"加载的不是我打开的那个文件"。
        /// 把源文件名拼进脚本名后，命令行一眼可读，排查问题时也不用再去翻 req_*.txt。
        /// 结果文件仍按 id 命名，不受影响。
        /// </summary>
        internal static string ScriptPath(string id, string friendlyName)
        {
            string basePath = ScriptPath(id);
            string hint = SanitizeForFileName(friendlyName);
            if (string.IsNullOrEmpty(hint))
            {
                return basePath;
            }
            // script_<id>.lsp → script_<id>__<hint>.lsp
            string dir = Path.GetDirectoryName(basePath);
            string name = Path.GetFileNameWithoutExtension(basePath);
            return Path.Combine(dir ?? string.Empty, name + "__" + hint + ".lsp");
        }

        /// <summary>把任意文本变成可以安全出现在文件名里的短标记（保留中文与扩展名）。</summary>
        internal static string SanitizeForFileName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }
            // 只取最后一段，避免把整条路径塞进文件名
            string leaf = Path.GetFileName(name);
            if (string.IsNullOrEmpty(leaf))
            {
                leaf = name;
            }
            StringBuilder sb = new StringBuilder(leaf.Length);
            foreach (char ch in leaf)
            {
                bool bad = ch < 32 || ch == '\\' || ch == '/' || ch == ':' || ch == '*'
                    || ch == '?' || ch == '"' || ch == '<' || ch == '>' || ch == '|';
                sb.Append(bad ? '_' : ch);
            }
            string text = sb.ToString().Trim();
            // 文件名总长留余量：script_<32 位 id>__<这里>，超过 60 就截断
            if (text.Length > 60)
            {
                text = text.Substring(0, 60);
            }
            return text;
        }

        internal static string ResultPath(string id)
        {
            return FreePress.Debugger.Core.LispBridge.ResultPath(id);
        }

        internal static bool TryReadScriptResult(string id, out string line)
        {
            return FreePress.Debugger.Core.LispBridge.TryReadScriptResult(id, out line);
        }
    }
}
