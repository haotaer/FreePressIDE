using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// 「对话框里的异常绝不带崩 CAD」。
    ///
    /// FDCL 的每次交互都是这样走的：WPF 事件 → host.RaiseEvent → SendStringToExecute →
    /// LISP 处理函数。中间任何一环抛异常，如果是 WPF 事件处理器抛的，异常会回到
    /// CAD 的托管宿主里；AutoCAD / 中望 / 浩辰 都没有 .NET 的终止兜底对话框，
    /// 结果就是进程直接消失 —— 用户正在画的图连保存机会都没有。
    ///
    /// 所以这里做三件事：
    ///   1. 装 WPF 调度器兜底：只有异常栈里确实出现 FDCL / FreePress 的帧时才置
    ///      Handled，别人的异常原样放行（不替 CAD 掩盖它自己的问题）；
    ///   2. 提供 Run/Run(T) 给所有能被 CAD 或 WPF 直接调到的入口包一层；
    ///   3. AppDomain / Task 级别只做落盘记录。
    ///
    /// 落盘位置与 FDCL 主日志同目录：%APPDATA%\FreePress\crashes\。
    /// </summary>
    public static class FdclGuard
    {
        private static bool _installed;

        /// <summary>被拦下的异常次数（FDCLINFO 会显示）。</summary>
        public static int InterceptCount { get; private set; }

        /// <summary>最近一次被拦下的异常类型与消息，供状态命令查看。</summary>
        public static string LastError { get; private set; }

        /// <summary>崩溃日志目录。</summary>
        public static string CrashDirectory
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "FreePress", "crashes");
                try { Directory.CreateDirectory(dir); } catch { }
                return dir;
            }
        }

        /// <summary>安装全局兜底（幂等）。</summary>
        public static void Install()
        {
            if (_installed)
            {
                return;
            }
            _installed = true;

            try
            {
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    try
                    {
                        Exception exception = e != null ? e.ExceptionObject as Exception : null;
                        if (exception != null)
                        {
                            WriteCrashFile(exception, "AppDomain 未处理异常"
                                + (e.IsTerminating ? "（进程即将终止）" : string.Empty));
                        }
                    }
                    catch (Exception)
                    {
                        // 已经是最外层，再抛就真没了。
                    }
                };
            }
            catch (Exception)
            {
                // 忽略。
            }

            try
            {
                TaskScheduler.UnobservedTaskException += delegate(object sender, UnobservedTaskExceptionEventArgs e)
                {
                    try
                    {
                        if (e != null && e.Exception != null)
                        {
                            WriteCrashFile(e.Exception, "后台任务未观察异常");
                            e.SetObserved();
                        }
                    }
                    catch (Exception)
                    {
                        // 忽略。
                    }
                };
            }
            catch (Exception)
            {
                // 忽略。
            }

            try
            {
                // 在 Initialize（CAD 主线程）里调用，取到的就是 CAD 的 UI 调度器。
                GuardDispatcher(Dispatcher.CurrentDispatcher);
            }
            catch (Exception)
            {
                // 非 WPF 宿主跳过。
            }
        }

        private static readonly ConditionalWeakTable<Dispatcher, object> GuardedDispatchers =
            new ConditionalWeakTable<Dispatcher, object>();
        private static readonly object DispatcherGate = new object();

        /// <summary>
        /// 给任意 WPF Dispatcher 挂兜底（幂等）。窗口可能建在与 Initialize 不同的线程上
        /// （宿主线程 / 预览线程），所有会承载 FDCL 窗口的 Dispatcher 都要挂上同一套拦截。
        /// </summary>
        public static void GuardDispatcher(Dispatcher dispatcher)
        {
            if (dispatcher == null) return;
            lock (DispatcherGate)
            {
                object dummy;
                if (GuardedDispatchers.TryGetValue(dispatcher, out dummy)) return;
                try { GuardedDispatchers.Add(dispatcher, new object()); }
                catch { return; }
            }
            try { dispatcher.UnhandledException += OnDispatcherUnhandled; } catch { }
        }

        private static void OnDispatcherUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            try
            {
                if (e == null || e.Exception == null)
                {
                    return;
                }

                // 只接自家的异常：CAD 自己的 bug 不该被我们悄悄吞掉。
                if (!IsOurCode(e.Exception))
                {
                    return;
                }

                InterceptCount++;
                LastError = e.Exception.GetType().Name + ": " + e.Exception.Message;
                WriteCrashFile(e.Exception, "WPF 调度器异常（已拦截，未交给 CAD）");
                e.Handled = true;
            }
            catch (Exception)
            {
                // 判断本身出错就按原样交给 CAD。
            }
        }

        /// <summary>异常栈里是否有 FDCL / FreePress 的帧。</summary>
        public static bool IsOurCode(Exception exception)
        {
            return IsOurCode(exception, 0);
        }

        private static bool IsOurCode(Exception exception, int depth)
        {
            if (exception == null || depth > 8)
            {
                return false;
            }

            try
            {
                // 1) 异常本身就是自家类型（自定义异常通常由自家代码抛出，栈里可能已被内联/包装掉）。
                Type exceptionType = exception.GetType();
                Assembly typeAssembly = exceptionType != null ? exceptionType.Assembly : null;
                if (IsOurAssembly(typeAssembly != null ? typeAssembly.GetName().Name : null))
                {
                    return true;
                }

                // 2) 异常栈里有自家程序集的帧。
                StackTrace trace = new StackTrace(exception, false);
                for (int i = 0; i < trace.FrameCount; i++)
                {
                    MethodBase method = trace.GetFrame(i).GetMethod();
                    if (method == null)
                    {
                        continue;
                    }

                    Type type = method.DeclaringType;
                    Assembly assembly = type != null ? type.Assembly : method.Module.Assembly;
                    string name = assembly != null ? assembly.GetName().Name : string.Empty;
                    if (IsOurAssembly(name))
                    {
                        return true;
                    }
                }

                // 3) 内层异常（TargetInvocationException / TypeInitializationException 等包装）。
                if (exception.InnerException != null && IsOurCode(exception.InnerException, depth + 1))
                {
                    return true;
                }
                AggregateException aggregate = exception as AggregateException;
                if (aggregate != null && aggregate.InnerExceptions != null)
                {
                    for (int i = 0; i < aggregate.InnerExceptions.Count; i++)
                    {
                        if (IsOurCode(aggregate.InnerExceptions[i], depth + 1))
                        {
                            return true;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // 取不到栈就放行。
            }
            return false;
        }

        private static bool IsOurAssembly(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            // 只用明确的自有程序集前缀，不能把 "Fdcl*" 一律当自己人（别家插件也可能叫 FdclXxx）。
            return name.Equals("FreePressIde.Fdcl", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("FreePress", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("FreeFdcl", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("FreeDebugger", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// [LispFunction] 入口的统一异常出口：被测入口抛出的任何异常都在这里消化成 nil，
        /// 同时写日志/错误行，绝不把托管异常抛回 CAD/中望/浩辰的 LISP 引擎。
        /// </summary>
        public static ResultBuffer LispError(string name, Exception exception)
        {
            try
            {
                InterceptCount++;
                LastError = (name ?? string.Empty) + "：" + (exception != null ? exception.GetType().Name + ": " + exception.Message : "unknown");
                if (exception != null)
                {
                    FdclSession.Log((name ?? "lisp") + " 异常：" + exception);
                    // 只有真正来自自家代码的异常才写崩溃文件，普通 LISP 参数错误只记主日志，避免刷盘。
                    if (IsOurCode(exception)) WriteCrashFile(exception, name ?? "lisp");
                    try { Lisp.Write("; error: " + name + ": " + exception.Message); } catch { }
                }
            }
            catch (Exception)
            {
                // 已经是最后一道防线。
            }
            try { return Lisp.ToNil(); }
            catch (Exception) { return new ResultBuffer(); }
        }

        /// <summary>包住一个入口：异常就地消化，绝不外抛。</summary>
        public static void Run(string context, Action body)
        {
            if (body == null)
            {
                return;
            }

            try
            {
                body();
            }
            catch (Exception ex)
            {
                Handle(ex, context);
            }
        }

        /// <summary>包住一个有返回值的入口：异常时返回 fallback。</summary>
        public static T Run<T>(string context, Func<T> body, T fallback)
        {
            if (body == null)
            {
                return fallback;
            }

            try
            {
                return body();
            }
            catch (Exception ex)
            {
                Handle(ex, context);
                return fallback;
            }
        }

        /// <summary>统一处理被拦下的异常：计数 + 落盘 + 主日志 + 命令行提示。</summary>
        public static void Handle(Exception exception, string context)
        {
            if (exception == null)
            {
                return;
            }

            InterceptCount++;
            LastError = (context ?? string.Empty) + "：" + exception.GetType().Name + ": " + exception.Message;

            string path = WriteCrashFile(exception, context);
            FdclSession.Log((context ?? "异常") + "：" + exception.GetType().Name + ": " + exception.Message
                + (string.IsNullOrEmpty(path) ? string.Empty : "（" + path + "）"));

            try
            {
                Lisp.Write("[Fdcl] " + (string.IsNullOrEmpty(context) ? "内部异常" : context)
                    + "：" + exception.Message + "（已拦截，CAD 未受影响）");
            }
            catch (Exception)
            {
                // 没有文档上下文时提示不出就算了。
            }
        }

        private static string WriteCrashFile(Exception exception, string context)
        {
            try
            {
                string path = Path.Combine(CrashDirectory,
                    "crash-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("──────── " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
                sb.AppendLine("上下文：" + (context ?? string.Empty));
                sb.AppendLine("CAD   ：" + SafeProductName());
                sb.AppendLine(exception.ToString());
                sb.AppendLine();
                File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
                return path;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private static string SafeProductName()
        {
            try
            {
                object version = AcApp.Version;
                return Convert.ToString(version, System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (Exception)
            {
                return "未知";
            }
        }
    }
}
