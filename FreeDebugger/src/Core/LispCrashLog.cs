using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace FreePress.Debugger.Core
{
    /// <summary>
    /// 崩溃日志：把 .NET 侧没被业务代码接住的异常落到磁盘。
    ///
    /// 为什么 CAD 里光靠命令行不够：命令失败后 CAD 会把错误折成一句
    /// "命令失败"或直接吞掉，进程里也没有异常对话框；如果异常发生在
    /// Idle 回调、事件处理器这类地方，用户看到的现象就是"点了没反应"。
    /// 落一份带完整堆栈的文件，事后才有得查。
    ///
    /// 位置：%TEMP%\FreeLispDebugger\crashes\crash-yyyyMMdd.log
    /// 单个文件超过上限就换新文件，避免长期使用把磁盘写满。
    /// </summary>
    public static class LispCrashLog
    {
        private const long MaxBytes = 2L * 1024 * 1024;

        /// <summary>崩溃日志目录。</summary>
        public static string DirectoryPath
        {
            get
            {
                string dir = Path.Combine(Path.GetTempPath(), "FreeLispDebugger", "crashes");
                try { Directory.CreateDirectory(dir); } catch { }
                return dir;
            }
        }

        /// <summary>当前日志文件（按天分文件，超过上限自动换序号）。</summary>
        public static string LogPath
        {
            get
            {
                string stem = "crash-" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                string dir = DirectoryPath;
                string path = Path.Combine(dir, stem + ".log");
                try
                {
                    int index = 1;
                    while (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                    {
                        path = Path.Combine(dir, stem + "-" + index.ToString(CultureInfo.InvariantCulture) + ".log");
                        index++;
                    }
                }
                catch
                {
                    // 取不到长度就用第一个文件名，追加失败会在下面被吞掉。
                }
                return path;
            }
        }

        /// <summary>写一条带完整堆栈的异常记录。返回写入的文件路径（失败返回空）。</summary>
        public static string Write(Exception exception, string context)
        {
            if (exception == null)
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("──────── " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            sb.AppendLine("上下文：" + (context ?? string.Empty));
            sb.AppendLine("平台  ：" + SafeProduct());
            sb.AppendLine("类型  ：" + exception.GetType().FullName);
            sb.AppendLine("消息  ：" + exception.Message);
            sb.AppendLine("堆栈  ：");
            sb.AppendLine(exception.ToString());
            AppendInner(sb, exception.InnerException, 1);
            return Append(sb.ToString());
        }

        private static void AppendInner(StringBuilder sb, Exception inner, int depth)
        {
            while (inner != null && depth <= 4)
            {
                sb.AppendLine("--- 内层异常 " + depth.ToString(CultureInfo.InvariantCulture)
                    + "：" + inner.GetType().FullName + "：" + inner.Message);
                sb.AppendLine(inner.ToString());
                inner = inner.InnerException;
                depth++;
            }
        }

        /// <summary>写一段纯文本（用于记录"异常但拿不到 Exception 对象"的情况）。</summary>
        public static string WriteText(string context, string text)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("──────── " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            sb.AppendLine("上下文：" + (context ?? string.Empty));
            sb.AppendLine("平台  ：" + SafeProduct());
            sb.AppendLine(text ?? string.Empty);
            return Append(sb.ToString());
        }

        private static string Append(string content)
        {
            string path = LogPath;
            try
            {
                File.AppendAllText(path, content, new UTF8Encoding(false));
                return path;
            }
            catch (Exception)
            {
                // 磁盘满/无权限时不再连环抛异常。
                return string.Empty;
            }
        }

        /// <summary>
        /// 当前平台名。这里刻意用 CadPlatform 而不是 CAD 的 API：
        /// 崩溃路径上任何一次 CAD 调用都可能再抛异常。
        /// </summary>
        private static string SafeProduct()
        {
            try
            {
                return CadPlatform.DisplayName;
            }
            catch (Exception)
            {
                return "未知";
            }
        }
    }
}
