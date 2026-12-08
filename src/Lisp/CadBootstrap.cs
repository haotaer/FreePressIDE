using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using FreePress.Debugger.Core;

namespace FreePressIde.Lisp
{
    /// <summary>"加载到 CAD"的结果：宿主实例 + 失败原因（成功时为空）。</summary>
    public sealed class CadBootstrapResult
    {
        public CadHostInfo Host;
        public string Message = string.Empty;

        public bool Success
        {
            get { return Host != null; }
        }
    }

    /// <summary>
    /// 把 CAD 侧插件送进"已经在跑"或"刚拉起来"的 CAD，然后再加载 LISP。
    ///
    /// 几个必须先说清楚的事实（决定了这里的实现方式）：
    ///
    /// 1. .NET 程序集是**进程级**的。NETLOAD 一次，整个 CAD 进程共用一个 AppDomain，
    ///    所有已打开图纸都能用到插件里的命令 —— 不需要（也不能）逐文档加载。
    /// 2. 但 AutoLISP 的命名空间是**按文档**隔离的：*error*、setq 的变量、加载过的
    ///    defun 都只属于那张图纸。所以插件加载后要逐文档各装一次错误监视，
    ///    由 CAD 侧 LispBridgeHost 在空闲时补齐（新开图纸也会自动补）。
    /// 3. NETLOAD 本身没有命令行参数，FILEDIA=1 时弹文件对话框，自动化会卡住。
    ///    所以先用 FILEDIA=0 把提示挪到命令行，再 (command "_.NETLOAD" "路径")。
    /// 4. 路径不在受信任目录时，CAD 会弹安全警告（也是模态框）。先把它加进
    ///    TRUSTEDPATHS，并在 NETLOAD 期间临时关掉 SECURELOAD，两重保险。
    /// 5. 已经在跑的 CAD，只能用 COM（GetActiveObject）往它的命令行塞脚本；
    ///    ROT 只能拿到"某一个"实例，同版本多开时无法精确指定 —— 这种情况靠
    ///    "装完看哪个进程出现了新心跳"来纠正目标。
    /// </summary>
    public static class CadBootstrap
    {
        /// <summary>
        /// 插件位置：AutoCAD 版直接放 IDE 根目录（FreeLispDebugger.dll 与 FreePressIde.Fdcl.dll 同目录，
        /// FREEPRESSLOAD 才能一起加载）；中望 / 浩辰各自落在 cad\zwcad、cad\gstarcad。
        /// </summary>
        public static string PluginDirectory(CadProductKind kind)
        {
            string ideDir = IdeDirectory();
            if (kind == CadProductKind.GstarCAD) return Path.Combine(ideDir, "cad", "gstarcad");
            if (kind == CadProductKind.ZWCAD) return Path.Combine(ideDir, "cad", "zwcad");
            return ideDir;
        }

        /// <summary>
        /// IDE 所在目录。用程序集位置而不是 BaseDirectory：被别的进程（脚本、调试宿主）
        /// 加载时 BaseDirectory 是宿主的目录，插件就会找错地方。
        /// </summary>
        private static string IdeDirectory()
        {
            try
            {
                string location = typeof(CadBootstrap).Assembly.Location;
                if (!string.IsNullOrEmpty(location))
                {
                    string dir = Path.GetDirectoryName(location);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        return dir;
                    }
                }
            }
            catch (Exception)
            {
                // 单文件/内存加载时取不到，退回 BaseDirectory。
            }
            return AppDomain.CurrentDomain.BaseDirectory;
        }

        public static string PluginPath(CadProductKind kind)
        {
            return Path.Combine(PluginDirectory(kind), CadConnection.BridgeDllName);
        }

        /// <summary>插件是否已经就位（IDE 目录里有这个文件）。</summary>
        public static bool HasPlugin(CadProductKind kind)
        {
            try
            {
                return File.Exists(PluginPath(kind));
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ------------------------------------------------------------------
        // NETLOAD 脚本
        // ------------------------------------------------------------------

        /// <summary>
        /// 生成一条可在 CAD 命令行直接执行的 LISP：登记受信任路径 → 关对话框 →
        /// NETLOAD → 还原设置。整条是**单行**，SendCommand 会把它当一次输入。
        /// </summary>
        public static string BuildNetloadCommand(string dllPath)
        {
            string dll = (dllPath ?? string.Empty).Replace('\\', '/');
            string dir = Path.GetDirectoryName(dllPath ?? string.Empty);
            dir = (dir ?? string.Empty).Replace('\\', '/');

            var sb = new StringBuilder();
            sb.Append("(progn");
            sb.Append(" (setq __fp_td (getvar \"TRUSTEDPATHS\"))");
            sb.Append(" (vl-catch-all-apply 'setvar (list \"TRUSTEDPATHS\"");
            sb.Append(" (if (or (= __fp_td \"\") (wcmatch (strcase __fp_td) (strcase (strcat \"*" + dir + "*\"))))");
            sb.Append(" __fp_td (strcat __fp_td \";" + dir + "\"))))");
            sb.Append(" (setq __fp_fd (getvar \"FILEDIA\") __fp_sl (getvar \"SECURELOAD\"))");
            sb.Append(" (setvar \"FILEDIA\" 0)");
            sb.Append(" (vl-catch-all-apply 'setvar (list \"SECURELOAD\" 0))");
            sb.Append(" (command \"_.NETLOAD\" \"" + dll + "\")");
            sb.Append(" (vl-catch-all-apply 'setvar (list \"SECURELOAD\" __fp_sl))");
            sb.Append(" (setvar \"FILEDIA\" __fp_fd)");
            sb.Append(" (princ))");
            return sb.ToString();
        }

        // ------------------------------------------------------------------
        // 新开 / 附加
        // ------------------------------------------------------------------

        /// <summary>
        /// 新开一个 CAD 实例（不打开图纸，减少启动等待），返回进程号；失败返回 0。
        /// </summary>
        public static int Launch(CadProduct product, Action<string> log)
        {
            if (product == null || string.IsNullOrEmpty(product.ExePath) || !File.Exists(product.ExePath))
            {
                Report(log, "[CAD] 找不到可执行文件，无法启动。");
                return 0;
            }

            try
            {
                var info = new ProcessStartInfo
                {
                    FileName = product.ExePath,
                    WorkingDirectory = Path.GetDirectoryName(product.ExePath) ?? string.Empty,
                    Arguments = "/nologo"
                };
                Process process = Process.Start(info);
                if (process == null)
                {
                    return 0;
                }

                Report(log, "[CAD] 已启动 " + product.DisplayName + "（pid " + process.Id + "），等它就绪…");
                return process.Id;
            }
            catch (Exception ex)
            {
                Report(log, "[CAD] 启动失败：" + ex.Message);
                return 0;
            }
        }

        private static void Report(Action<string> log, string message)
        {
            if (log != null)
            {
                try
                {
                    log(message);
                }
                catch (Exception)
                {
                    // 日志回调失败不影响主流程。
                }
            }
        }

        /// <summary>
        /// 等 CAD 的 COM 自动化可用（进程刚起时 ROT 还没登记）。
        /// 返回可用的 COM 对象；超时返回 null。
        /// </summary>
        public static object WaitForAutomation(CadProduct product, int processId, int timeoutSeconds, Action<string> log)
        {
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < timeoutSeconds)
            {
                // 进程自己先退了就别再等了：许可证失效、被策略禁用、
                // 或者已有实例接管（AutoCAD 单实例，第二个进程会立刻退出）都会这样。
                if (processId > 0 && !IsProcessAlive(processId))
                {
                    Report(log, "[CAD] 进程 " + processId + " 已经退出，停止等待。");
                    return null;
                }

                object app = TryGetRunning(product.ProgId);
                if (app != null)
                {
                    Report(log, "[CAD] COM 已就绪（" + (int)watch.Elapsed.TotalSeconds + " 秒）。");
                    return app;
                }
                Thread.Sleep(700);
            }

            Report(log, "[CAD] 等了 " + timeoutSeconds + " 秒仍拿不到 COM 自动化入口。");
            return null;
        }

        /// <summary>进程还在不在（用来区分"启动失败"和"只是慢"）。</summary>
        public static bool IsProcessAlive(int processId)
        {
            try
            {
                using (Process process = Process.GetProcessById(processId))
                {
                    return !process.HasExited;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 往目标 CAD 发一条脚本（走 COM ActiveDocument.SendCommand）。
        /// 返回空字符串表示已发出；否则是失败原因。
        /// </summary>
        public static string SendCommand(CadProduct product, string script, int timeoutSeconds, Action<string> log)
        {
            object app = TryGetRunning(product.ProgId);
            if (app == null)
            {
                return "连不上 " + product.DisplayName + " 的 COM 自动化（CAD 未完全启动、或被以更高权限运行）。";
            }

            string error = string.Empty;
            Exception failure = null;
            var thread = new Thread(() =>
            {
                // AutoCAD 刚起来、或正在忙的时候会回 RPC_E_CALL_REJECTED
                // （"被呼叫方拒绝接收呼叫"）。这不是失败，隔一秒再发即可，最多试 40 次。
                for (int attempt = 1; attempt <= 40; attempt++)
                {
                    try
                    {
                        object document = GetDocument(app);
                        if (document == null)
                        {
                            Thread.Sleep(1000);
                            continue;
                        }

                        document.GetType().InvokeMember(
                            "SendCommand",
                            BindingFlags.InvokeMethod,
                            null,
                            document,
                            new object[] { script });
                        failure = null;
                        return;
                    }
                    catch (Exception ex)
                    {
                        Exception inner = Simplify(ex);
                        if (!IsRetryable(inner) || attempt == 40)
                        {
                            failure = inner;
                            return;
                        }
                        Thread.Sleep(1000);
                    }
                }

                error = "CAD 里没有可用的图纸，无法执行命令。";
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            if (!thread.Join(TimeSpan.FromSeconds(timeoutSeconds)))
            {
                Report(log, "[CAD] 命令已发出，但 " + timeoutSeconds + " 秒内没有返回（CAD 可能弹了对话框）。");
                return string.Empty;
            }

            if (failure != null)
            {
                return "CAD 执行命令失败：" + Simplify(failure).Message;
            }
            return error;
        }

        /// <summary>取 ActiveDocument；没有图纸就先新建一个（NETLOAD 需要文档上下文）。</summary>
        private static object GetDocument(object app)
        {
            try
            {
                object active = app.GetType().InvokeMember(
                    "ActiveDocument", BindingFlags.GetProperty, null, app, null);
                if (active != null)
                {
                    return active;
                }
            }
            catch (Exception)
            {
                // 没有文档时取属性会抛异常，落到下面新建。
            }

            object documents = app.GetType().InvokeMember(
                "Documents", BindingFlags.GetProperty, null, app, null);
            if (documents == null)
            {
                return null;
            }

            try
            {
                return documents.GetType().InvokeMember(
                    "Add", BindingFlags.InvokeMethod, null, documents, null);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>CAD 忙/还在启动时返回的这些 HRESULT 只是"现在别发"，过一会儿再试即可。</summary>
        private static bool IsRetryable(Exception exception)
        {
            COMException com = exception as COMException;
            if (com == null)
            {
                return false;
            }

            return com.HResult == unchecked((int)0x80010001)   // RPC_E_CALL_REJECTED
                || com.HResult == unchecked((int)0x8001010A)   // RPC_E_SERVERCALL_RETRYLATER
                || com.HResult == unchecked((int)0x80010108);  // RPC_E_DISCONNECTED
        }

        private static Exception Simplify(Exception exception)
        {
            return exception is TargetInvocationException && exception.InnerException != null
                ? exception.InnerException
                : exception;
        }

        // ------------------------------------------------------------------
        // COM：拿已经在跑的那个实例
        // ------------------------------------------------------------------

        /// <summary>按 ProgID 取正在运行的 COM 对象；没有则返回 null。</summary>
        public static object TryGetRunning(string progId)
        {
            if (string.IsNullOrEmpty(progId))
            {
                return null;
            }

            try
            {
                Type type = Type.GetTypeFromProgID(progId, false);
                if (type == null)
                {
                    return null;
                }

                Guid clsid = type.GUID;
                object unknown;
                GetActiveObject(ref clsid, IntPtr.Zero, out unknown);
                return unknown;
            }
            catch (Exception)
            {
                return null;
            }
        }

        [DllImport("oleaut32.dll", PreserveSig = false)]
        private static extern void GetActiveObject(
            ref Guid rclsid,
            IntPtr reserved,
            [MarshalAs(UnmanagedType.IUnknown)] out object unknown);

        // ------------------------------------------------------------------
        // 主流程
        // ------------------------------------------------------------------

        /// <summary>
        /// 确保目标 CAD 里有本插件，并把 IDE 的投递目标切到它。
        ///
        /// reuseHost 非空 = 用这个已经在跑的实例；为空 = 按 product 新开一个。
        /// 返回结果对象（宿主 + 失败原因）；不用 out 参数，调用方和脚本都更好处理。
        /// </summary>
        public static CadBootstrapResult EnsurePlugin(CadProduct product, CadHostInfo reuseHost,
            int timeoutSeconds, Action<string> log)
        {
            var result = new CadBootstrapResult();

            if (!HasPlugin(product.Kind))
            {
                result.Message = "IDE 目录里没有 " + product.Flavor + " 版插件："
                    + PluginPath(product.Kind) + "。先运行 FreeDebugger\\build-FreeDebugger.ps1 生成。";
                return result;
            }

            string dll = PluginPath(product.Kind);

            // 已经在跑、且插件已是当前协议：直接用，不重复 NETLOAD
            //（.NET 程序集在同一进程里重复加载会报"已加载"，还会留下半个旧状态）。
            if (reuseHost != null && reuseHost.IsCurrentProtocol)
            {
                CadHosts.Use(reuseHost);
                Report(log, "[CAD] 目标已是当前插件：" + reuseHost.DisplayName);
                result.Host = reuseHost;
                return result;
            }

            // 旧协议：进程里的程序集换不掉，只能重启该 CAD；明确说清楚，
            // 不要去 NETLOAD 一遍然后看着"没反应"。
            if (reuseHost != null && !string.IsNullOrEmpty(reuseHost.Protocol))
            {
                result.Message = reuseHost.DisplayName + " 里装的是旧版插件（协议 "
                    + reuseHost.Protocol + "，本 IDE 需要 " + LispBridge.ProtocolVersion + "）。"
                    + ".NET 程序集无法在 CAD 进程内替换：请关掉这个 CAD 重新打开，或改用「新开实例」。";
                return result;
            }

            int pid = 0;
            if (reuseHost != null)
            {
                pid = reuseHost.ProcessId;
                Report(log, "[CAD] 使用已打开的实例：" + reuseHost.DisplayName);
            }
            else
            {
                // AutoCAD 是单实例的：同一个 exe 已经在跑时，再启动只会把请求交接给
                // 已有进程然后自己退出，白等一轮。这种情况直接对已有进程做 COM 注入。
                RunningProcess existing = FindRunning(product);
                if (existing != null && existing.Host != null && existing.Host.IsCurrentProtocol)
                {
                    CadHosts.Use(existing.Host);
                    Report(log, "[CAD] 已有装有插件的实例，直接使用：" + existing.Host.DisplayName);
                    result.Host = existing.Host;
                    return result;
                }

                if (existing != null)
                {
                    pid = existing.ProcessId;
                    Report(log, "[CAD] 已有同版本实例在跑（pid " + pid + "），直接给它装插件。");
                }
                else
                {
                    pid = Launch(product, log);
                    if (pid == 0)
                    {
                        result.Message = "启动 " + product.DisplayName + " 失败。";
                        return result;
                    }
                }

                object app = WaitForAutomation(product, pid, timeoutSeconds, log);
                if (app == null)
                {
                    bool alive = pid > 0 && IsProcessAlive(pid);
                    result.Message = alive
                        ? (product.DisplayName + " 还在启动，但 " + timeoutSeconds
                            + " 秒内 COM 自动化没就绪（可能停在许可证/登录/安全提示窗口）。"
                            + "手工确认 CAD 能正常新建图纸后，再点一次「加载到 CAD」。")
                        : (product.DisplayName + " 启动后立即退出了：可能是许可证失效、被策略禁用，"
                            + "或这次启动被已有实例接管。请确认它能独立打开。");
                    return result;
                }
            }

            DateTime since = DateTime.UtcNow.AddSeconds(-1);
            string sendError = SendCommand(product, BuildNetloadCommand(dll), 90, log);
            if (!string.IsNullOrEmpty(sendError))
            {
                result.Message = sendError;
                return result;
            }

            Report(log, "[CAD] 已发送 NETLOAD：" + dll + "，等待插件心跳…");
            CadHostInfo host = WaitForHost(pid, timeoutSeconds, since, log);
            if (host == null)
            {
                result.Message = "NETLOAD 已发出，但没等到插件心跳。可能是 CAD 弹了安全/文件对话框，"
                    + "或插件依赖缺失（同目录需要 System.Data.SQLite.dll、ICSharpCode.AvalonEdit.dll、x64\\SQLite.Interop.dll）。";
                return result;
            }

            CadHosts.Use(host);
            result.Host = host;
            return result;
        }

        /// <summary>同一个可执行文件是否已经在跑（不管装没装插件）。</summary>
        private static RunningProcess FindRunning(CadProduct product)
        {
            if (product == null || string.IsNullOrEmpty(product.ExePath))
            {
                return null;
            }

            foreach (RunningProcess process in CadHosts.DiscoverRunning())
            {
                if (!string.IsNullOrEmpty(process.ExePath)
                    && string.Equals(process.ExePath, product.ExePath, StringComparison.OrdinalIgnoreCase))
                {
                    return process;
                }
            }
            return null;
        }
        /// <summary>
        /// 等某个进程的心跳出现。pid=0 表示不限定（同版本多开时只能这样），
        /// since 用来排除装之前就存在的旧心跳。
        /// </summary>
        private static CadHostInfo WaitForHost(int pid, int timeoutSeconds, DateTime since, Action<string> log)
        {
            var watch = Stopwatch.StartNew();
            DateTime lastNotice = DateTime.MinValue;
            while (watch.Elapsed.TotalSeconds < timeoutSeconds)
            {
                foreach (CadHostInfo host in CadHosts.DiscoverHosts())
                {
                    if (pid > 0 && host.ProcessId != pid)
                    {
                        continue;
                    }
                    if (host.LastSeenUtc < since)
                    {
                        continue;
                    }
                    Report(log, "[CAD] 插件已就绪：" + host.DisplayName + "（协议 " + host.Protocol + "）。");
                    return host;
                }

                if (DateTime.UtcNow - lastNotice > TimeSpan.FromSeconds(10))
                {
                    lastNotice = DateTime.UtcNow;
                    Report(log, "[CAD] 仍在等插件心跳…（" + (int)watch.Elapsed.TotalSeconds + " 秒）");
                }
                Thread.Sleep(500);
            }
            return null;
        }
    }
}
