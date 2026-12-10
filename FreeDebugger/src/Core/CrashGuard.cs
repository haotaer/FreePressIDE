using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace FreePress.Debugger.Core
{
    /// <summary>
    /// 「绝不让插件把 CAD 带崩」的最后一道闸。
    ///
    /// CAD 不是普通宿主：托管异常一旦从**事件回调**里逃出去（DocumentActivated、
    /// Idle、WPF 事件、管道回调、定时器），AutoCAD / 中望 / 浩辰 里没有 .NET 的
    /// 兜底对话框，进程会直接退掉——用户画了三小时的图一起没了。所以：
    ///
    ///   1. 所有能被 CAD 直接调到的入口都用 <see cref="Run(string, Action)"/> 包一层，
    ///      异常就地吃掉、落盘、报给错误中心，函数正常返回；
    ///   2. 再挂 WPF 调度器兜底：只有异常栈里确实是我们自己的程序集时才置 Handled，
    ///      别人的异常原样放行——不能顺手掩盖 CAD 自身的问题；
    ///   3. AppDomain / Task 级别的也各挂一道，只做记录，不再往外抛。
    ///
    /// 唯一允许穿透的是调试器的「停止」标记：它必须让 LISP 求值失败，
    /// 那条路径由 LispBreakpointRuntime 自己识别并重抛。
    /// </summary>
    public static class CrashGuard
    {
        private static bool _installed;

        /// <summary>最近一次被拦下的异常（供命令/面板查看，没有则为 null）。</summary>
        public static Exception LastException { get; private set; }

        /// <summary>被拦下的异常次数。</summary>
        public static int InterceptCount { get; private set; }

        /// <summary>安装全局兜底。重复调用无副作用。</summary>
        public static void Install()
        {
            if (_installed)
            {
                return;
            }
            _installed = true;

            try
            {
                AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandled;
            }
            catch (Exception)
            {
                // 某些受限宿主不允许订阅，忽略。
            }

            try
            {
                TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
            }
            catch (Exception)
            {
                // 忽略。
            }

            try
            {
                // Initialize 是在 CAD 主线程上调用的，CurrentDispatcher 就是 CAD 的 UI 调度器。
                Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
                if (dispatcher != null)
                {
                    dispatcher.UnhandledException += OnDispatcherUnhandled;
                }
            }
            catch (Exception)
            {
                // 非 WPF 环境或没有调度器时跳过。
            }
        }

        private static void OnAppDomainUnhandled(object sender, UnhandledExceptionEventArgs e)
        {
            try
            {
                Exception exception = e != null ? e.ExceptionObject as Exception : null;
                if (exception != null)
                {
                    LispCrashLog.Write(exception, "AppDomain 未处理异常"
                        + (e.IsTerminating ? "（进程即将终止）" : string.Empty));
                }
            }
            catch (Exception)
            {
                // 这里再抛就真的救不回来了。
            }
        }

        private static void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            try
            {
                if (e != null && e.Exception != null)
                {
                    LispCrashLog.Write(e.Exception, "后台任务未观察异常");
                    e.SetObserved();
                }
            }
            catch (Exception)
            {
                // 忽略。
            }
        }

        private static void OnDispatcherUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            try
            {
                if (e == null || e.Exception == null)
                {
                    return;
                }

                // 只接自己家的异常：CAD 自身的 bug 不该被我们悄悄吞掉。
                if (!IsOurCode(e.Exception))
                {
                    return;
                }

                InterceptCount++;
                LastException = e.Exception;
                LispCrashLog.Write(e.Exception, "WPF 调度器异常（已拦截，未交给 CAD）");
                e.Handled = true;
            }
            catch (Exception)
            {
                // 判断过程本身出错也不要紧，异常按原样交给 CAD。
            }
        }

        /// <summary>异常栈里是否有本插件的帧。</summary>
        public static bool IsOurCode(Exception exception)
        {
            if (exception == null)
            {
                return false;
            }

            try
            {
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
                    if (string.IsNullOrEmpty(name))
                    {
                        continue;
                    }

                    if (name.StartsWith("FreePress", StringComparison.OrdinalIgnoreCase)
                        || name.StartsWith("FreeDebugger", StringComparison.OrdinalIgnoreCase)
                        || name.StartsWith("FreeFdcl", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch (Exception)
            {
                // 取不到栈就按"不是我们的"处理，宁可放行也不掩盖。
            }
            return false;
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
                InterceptCount++;
                LastException = ex;
                LispCrashLog.Write(ex, context);
                ReportToCad(ex, context);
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
                InterceptCount++;
                LastException = ex;
                LispCrashLog.Write(ex, context);
                ReportToCad(ex, context);
                return fallback;
            }
        }

        /// <summary>
        /// 把拦下的异常送给命令行的错误中心（如果可以）。
        /// 走反射式弱调用，避免 CrashGuard 反过来依赖 AutoCAD 命名空间。
        /// </summary>
        private static void ReportToCad(Exception exception, string context)
        {
            if (exception == null)
            {
                return;
            }

            try
            {
                Type monitor = typeof(CrashGuard).Assembly.GetType(
                    "FreePress.Debugger.AutoCAD.CadErrorMonitor", false);
                if (monitor == null)
                {
                    return;
                }

                MethodInfo method = monitor.GetMethod("ReportException",
                    BindingFlags.Public | BindingFlags.Static);
                if (method == null)
                {
                    return;
                }

                method.Invoke(null, new object[] { exception, context });
            }
            catch (Exception)
            {
                // 上报失败无所谓：崩溃日志已经落盘。
            }
        }
    }
}
