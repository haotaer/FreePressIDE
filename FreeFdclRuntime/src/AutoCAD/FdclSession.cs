using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
// AcApp（Application）由 PlatformUsings.cs 统一映射。

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// Fdcl 兼容层会话：管理已加载项目、已显示表单，并把控件事件派发回 AutoLISP。
    /// </summary>
    internal static class FdclSession
    {
        private static readonly Dictionary<string, FdclProjectInfo> Projects =
            new Dictionary<string, FdclProjectInfo>(StringComparer.OrdinalIgnoreCase);

        private static readonly List<FdclFormHost> Forms = new List<FdclFormHost>();

        private static readonly object Gate = new object();

        public static FdclFormHost LastForm { get; private set; }

        public static IEnumerable<FdclProjectInfo> LoadedProjects
        {
            get { return Projects.Values; }
        }

        public static IList<FdclFormHost> OpenForms
        {
            get { return Forms.AsReadOnly(); }
        }

        // ---------------- 项目 ----------------

        public static FdclProjectInfo LoadProject(string path, string key, bool reload, out string error)
        {
            error = null;
            FdclProjectInfo info = FdclProjectLoader.Load(path, key, out error);
            if (info == null) return null;

            lock (Gate)
            {
                FdclProjectInfo existing = null;
                if (!reload && Projects.TryGetValue(info.Key, out existing))
                    return existing;

                if (existing != null) UnloadProject(info.Key);
                Projects[info.Key] = info;
            }

            if (info.Warnings.Count > 0)
            {
                foreach (string warning in info.Warnings)
                    Lisp.Write("[Fdcl] " + warning);
            }

            Lisp.Write(string.Format("[Fdcl] 项目 {0} 已加载：{1} 个对话框，格式 {2}",
                info.Key, info.Doc.Dialogs.Count, info.Format ?? "未知"));
            return info;
        }

        /// <summary>把内存里加载好的项目登记进会话（dcl-Project-Import 用）。同名项目会先卸载。</summary>
        public static FdclProjectInfo RegisterProject(FdclProjectInfo info)
        {
            if (info == null || string.IsNullOrEmpty(info.Key)) return null;
            lock (Gate)
            {
                FdclProjectInfo existing;
                if (Projects.TryGetValue(info.Key, out existing) && existing != null)
                    UnloadProject(info.Key);
                Projects[info.Key] = info;
            }
            if (info.Warnings.Count > 0)
            {
                foreach (string warning in info.Warnings) Lisp.Write("[Fdcl] " + warning);
            }
            Lisp.Write(string.Format("[Fdcl] 项目 {0} 已导入：{1} 个对话框，格式 {2}",
                info.Key, info.Doc == null ? 0 : info.Doc.Dialogs.Count, info.Format ?? "未知"));
            return info;
        }

        public static bool UnloadProject(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;

            lock (Gate)
            {
                // 先关掉属于该项目的表单
                for (int i = Forms.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(Forms[i].ProjectKey, key, StringComparison.OrdinalIgnoreCase))
                    {
                        try { Forms[i].Close("unload"); } catch { }
                        Forms.RemoveAt(i);
                    }
                }
                return Projects.Remove(key);
            }
        }

        public static FdclProjectInfo FindProject(string keyOrPath)
        {
            if (string.IsNullOrEmpty(keyOrPath)) return null;

            lock (Gate)
            {
                FdclProjectInfo info;
                if (Projects.TryGetValue(keyOrPath, out info)) return info;

                string name = Path.GetFileNameWithoutExtension(keyOrPath);
                if (!string.IsNullOrEmpty(name) && Projects.TryGetValue(name, out info)) return info;

                // 按路径匹配
                foreach (FdclProjectInfo project in Projects.Values)
                {
                    if (string.Equals(project.LoadedPath, keyOrPath, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(project.RequestedPath, keyOrPath, StringComparison.OrdinalIgnoreCase))
                        return project;
                }
                return null;
            }
        }

        // ---------------- 表单 ----------------

        public static FdclFormHost ShowForm(string formPath, out string error)
        {
            error = null;

            string projectKey, formName;
            if (!SplitFormPath(formPath, out projectKey, out formName))
            {
                error = "对话框标识无效：" + (formPath ?? "nil");
                return null;
            }

            FdclProjectInfo project = null;
            FdclControl dialog = null;

            if (!string.IsNullOrEmpty(projectKey))
                project = FindProject(projectKey);

            if (project != null)
            {
                dialog = FindDialog(project, formName);
                if (dialog == null)
                {
                    error = "项目 " + project.Key + " 里没有对话框：" + formName;
                    return null;
                }
            }
            else
            {
                // 只给了对话框名：在所有已加载项目里找
                foreach (FdclProjectInfo candidate in Projects.Values)
                {
                    FdclControl found = FindDialog(candidate, formName);
                    if (found != null)
                    {
                        project = candidate;
                        dialog = found;
                        break;
                    }
                }
            }

            if (project == null || dialog == null)
            {
                error = "找不到对话框：" + (formPath ?? "nil")
                        + "（已加载项目：" + DescribeProjectKeys() + "）";
                return null;
            }

            // 同一张表单已经显示 → 激活它
            FdclFormHost opened = FindForm(project.Key + "/" + dialog.Name);
            if (opened != null && opened.IsAlive)
            {
                try { opened.Window.Activate(); }
                catch { }
                LastForm = opened;
                return opened;
            }

            FdclFormHost host = FdclFormHost.Show(project, dialog, out error);
            if (host == null) return null;

            lock (Gate) { Forms.Add(host); }
            LastForm = host;

            // 触发 #OnInitialize（垫片里以排队命令方式执行，不阻塞当前 LISP）
            host.RaiseInitialize();
            return host;
        }

        private static FdclControl FindDialog(FdclProjectInfo project, string formName)
        {
            if (project == null) return null;
            if (string.IsNullOrEmpty(formName))
                return project.Doc.Dialogs.Count > 0 ? project.Doc.Dialogs[0] : null;

            foreach (FdclControl dialog in project.Doc.Dialogs)
            {
                if (string.Equals(dialog.Name, formName, StringComparison.OrdinalIgnoreCase))
                    return dialog;
            }
            return null;
        }

        public static FdclFormHost FindForm(string formPath)
        {
            if (string.IsNullOrEmpty(formPath)) return LastForm;

            string projectKey, formName;
            if (!SplitFormPath(formPath, out projectKey, out formName)) return LastForm;

            lock (Gate)
            {
                for (int i = 0; i < Forms.Count; i++)
                {
                    FdclFormHost host = Forms[i];
                    if (!host.IsAlive) continue;
                    if (!string.IsNullOrEmpty(projectKey))
                    {
                        if (string.Equals(host.ProjectKey, projectKey, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(host.FormName, formName, StringComparison.OrdinalIgnoreCase))
                            return host;
                    }
                    else if (string.Equals(host.FormName, formName, StringComparison.OrdinalIgnoreCase))
                        return host;
                }
            }
            return null;
        }

        /// <summary>把 "Proj/Form/Tile" 拆成表单与控件 key。</summary>
        public static FdclFormHost FindFormAndTile(string tilePath, out string tileKey)
        {
            tileKey = null;
            if (string.IsNullOrEmpty(tilePath)) return LastForm;

            string[] parts = tilePath.Split('/');
            for (int take = parts.Length - 1; take >= 1; take--)
            {
                var formBuilder = new StringBuilder();
                for (int i = 0; i < take; i++)
                {
                    if (i > 0) formBuilder.Append('/');
                    formBuilder.Append(parts[i]);
                }
                FdclFormHost host = FindForm(formBuilder.ToString());
                if (host == null || !host.IsAlive) continue;

                var tileBuilder = new StringBuilder();
                for (int i = take; i < parts.Length; i++)
                {
                    if (i > take) tileBuilder.Append('/');
                    tileBuilder.Append(parts[i]);
                }
                string candidate = tileBuilder.ToString();
                if (host.Tiles.ContainsKey(candidate))
                {
                    tileKey = candidate;
                    return host;
                }
            }

            // 只给控件 key：先查当前表单
            if (LastForm != null && LastForm.Tiles.ContainsKey(tilePath))
            {
                tileKey = tilePath;
                return LastForm;
            }
            lock (Gate)
            {
                for (int i = Forms.Count - 1; i >= 0; i--)
                {
                    if (Forms[i].Tiles.ContainsKey(tilePath))
                    {
                        tileKey = tilePath;
                        return Forms[i];
                    }
                }
            }
            return null;
        }

        public static void RemoveForm(FdclFormHost host)
        {
            lock (Gate) { Forms.Remove(host); }
            try { if (host != null) ClearFocus(host.FullPath); } catch { }
            if (LastForm == host)
            {
                LastForm = null;
                for (int i = Forms.Count - 1; i >= 0; i--)
                {
                    if (Forms[i].IsAlive) { LastForm = Forms[i]; break; }
                }
            }
        }

        public static void CloseAll()
        {
            lock (Gate)
            {
                for (int i = Forms.Count - 1; i >= 0; i--)
                {
                    try { Forms[i].Close("shutdown"); } catch { }
                }
                Forms.Clear();
            }
            LastForm = null;
            ClearFocus(null);
        }

        // ---------------- 键盘焦点（dcl-GetFocus） ----------------

        private static readonly object FocusGate = new object();
        private static string _focusForm;
        private static string _focusKey;

        /// <summary>
        /// 记录最近一次获得键盘焦点的控件（独立宿主经 IPC 的 F 行上报，进程内表单直接回调）。
        /// 只存一行：dcl-GetFocus 的语义就是「此刻焦点在哪」。
        /// </summary>
        public static void SetFocus(string formPath, string key)
        {
            if (string.IsNullOrEmpty(formPath)) return;
            lock (FocusGate)
            {
                _focusForm = formPath;
                _focusKey = key ?? string.Empty;
            }
        }

        public static void ClearFocus(string formPath)
        {
            lock (FocusGate)
            {
                if (formPath != null && !string.Equals(_focusForm, formPath, StringComparison.OrdinalIgnoreCase)) return;
                _focusForm = null;
                _focusKey = null;
            }
        }

        public static bool TryGetFocus(out string formPath, out string key)
        {
            lock (FocusGate)
            {
                formPath = _focusForm;
                key = _focusKey;
            }
            return !string.IsNullOrEmpty(formPath) && !string.IsNullOrEmpty(key);
        }

        // ---------------- 事件派发 ----------------

        /// <summary>
        /// 进程内事件出口替身（CAD 之外的宿主 / 预览运行时用）：
        /// 非空时 DispatchEvent 不再发往 AutoLISP，而是把 (handler, formPath, closeReason)
        /// 交给它。CAD 正常运行时为 null，行为不变。
        /// </summary>
        public static Action<string, string, string> DispatchHook;

        public static void DispatchEvent(string handler, string formPath, string closeReason)
        {
            if (string.IsNullOrEmpty(handler)) return;
            Action<string, string, string> hook = DispatchHook;
            if (hook != null)
            {
                try { hook(handler, formPath, closeReason); }
                catch (Exception ex) { Log("事件钩子失败 " + handler + "：" + ex.Message); }
                return;
            }
            // CAD 相关代码放到单独方法：JIT 本方法时不解析 accoremgd，
            // 非 CAD 进程（预览运行 / 外部宿主）即使装了这份程序集也能只走钩子。
            try { DispatchEventCad(handler, formPath, closeReason); }
            catch (Exception ex) { Log("派发事件异常（已拦下）" + handler + "：" + ex.Message); }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void DispatchEventCad(string handler, string formPath, string closeReason)
        {
            Document doc;
            try
            {
                doc = AcApp.DocumentManager.MdiActiveDocument;
            }
            catch (Exception ex)
            {
                // 没有文档集合（CAD 启动早期 / 非 CAD 宿主）时不能把异常抛回 UI 线程
                Log("派发事件跳过（无文档上下文）" + handler + "：" + ex.Message);
                return;
            }
            if (doc == null) return;

            // 只用 fdcl:_ev 派发。以前按有无 closeReason 走 fdcl:_evbtn，一旦垫片里
            // _evbtn 没定义（历史版本、半截加载、用户换过垫片），点按钮只会在命令行丢一句
            // "no function definition: FDCL:_EVBTN"，界面一点反应都没有。
            // 再保险一层：_ev 本身也调不到时，直接 vl-catch-all-apply 调处理函数，
            // 保证"点了就有反应"。按钮点完要不要关窗，由处理函数自己 (fdcl:ui-close) 决定。
            string command = EventCommand(handler);

            try
            {
                doc.SendStringToExecute(command + "\n", true, false, false);
            }
            catch (Exception ex)
            {
                Log("派发事件失败 " + handler + "：" + ex.Message);
            }
        }

        /// <summary>
        /// 一批事件合并成一条 CAD 命令。连续输入/选择时如果每个事件各发一条
        /// SendStringToExecute，命令队列会被塞满，CAD 看起来就是"点了半天才动"。
        /// 合并后仍然按原顺序执行，错误由 vl-catch-all 隔离，不影响后面的处理函数。
        /// </summary>
        public static void DispatchEvents(IList<string> handlers)
        {
            if (handlers == null || handlers.Count == 0) return;
            Action<string, string, string> hook = DispatchHook;
            if (hook != null)
            {
                foreach (string handler in handlers)
                {
                    if (string.IsNullOrEmpty(handler)) continue;
                    try { hook(handler, null, null); }
                    catch (Exception ex) { Log("事件钩子失败 " + handler + "：" + ex.Message); }
                }
                return;
            }
            try { DispatchEventsCad(handlers); }
            catch (Exception ex) { Log("批量派发异常（已拦下）：" + ex.Message); }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void DispatchEventsCad(IList<string> handlers)
        {
            Document doc;
            try { doc = AcApp.DocumentManager.MdiActiveDocument; }
            catch (Exception ex) { Log("批量派发事件跳过（无文档上下文）：" + ex.Message); return; }
            if (doc == null) return;

            var command = new StringBuilder("(progn ");
            int count = 0;
            foreach (string handler in handlers)
            {
                if (string.IsNullOrEmpty(handler)) continue;
                command.Append(EventCommand(handler));
                if (++count >= 24)
                {
                    command.Append("(princ)) ");
                    try { doc.SendStringToExecute(command + "\n", true, false, false); }
                    catch (Exception ex) { Log("批量派发事件失败：" + ex.Message); }
                    command.Length = 0;
                    command.Append("(progn ");
                    count = 0;
                }
            }
            if (count == 0) return;
            command.Append("(princ)) ");

            try { doc.SendStringToExecute(command + "\n", true, false, false); }
            catch (Exception ex) { Log("批量派发事件失败：" + ex.Message); }
        }

        private static string EventCommand(string handler)
        {
            string name = Escape(handler);
            return "(if (vl-catch-all-error-p (vl-catch-all-apply 'fdcl:_ev (list \"" + name + "\"))) "
                   + "(vl-catch-all-apply '" + name + " nil)) ";
        }

        private static string Escape(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text.Replace("\\", "/").Replace("\"", "");
        }

        // ---------------- 路径拆分 ----------------

        public static bool SplitFormPath(string path, out string projectKey, out string formName)
        {
            projectKey = null;
            formName = null;
            if (string.IsNullOrEmpty(path)) return false;

            string text = path.Trim();
            int slash = text.IndexOf('/');
            if (slash < 0)
            {
                formName = text;
                return true;
            }

            projectKey = text.Substring(0, slash);
            formName = text.Substring(slash + 1);
            return true;
        }

        private static string DescribeProjectKeys()
        {
            if (Projects.Count == 0) return "无";
            var builder = new StringBuilder();
            foreach (string key in Projects.Keys)
            {
                if (builder.Length > 0) builder.Append("、");
                builder.Append(key);
            }
            return builder.ToString();
        }

        // ---------------- 日志 ----------------

        public static string LogPath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FreePress");
                try { Directory.CreateDirectory(dir); } catch { }
                return Path.Combine(dir, "Fdcl.log");
            }
        }

        public static void Log(string message)
        {
            try
            {
                if (string.IsNullOrEmpty(message)) return;
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine;
                lock (LogGate)
                {
                    // 事件密集时日志本身不能成为卡顿源：写文件移到后台线程，
                    // 队列满了丢最旧的，宁可少一条日志也不阻塞 CAD 主线程。
                    if (LogQueue.Count >= 4000) LogQueue.Dequeue();
                    LogQueue.Enqueue(line);
                    if (!LogWorkerRunning)
                    {
                        LogWorkerRunning = true;
                        var thread = new Thread(LogLoop);
                        thread.IsBackground = true;
                        thread.Name = "fdcl-log";
                        thread.Start();
                    }
                    Monitor.Pulse(LogGate);
                }
            }
            catch (Exception)
            {
                // 日志本身绝不能反过来让业务入口抛异常。
            }
        }

        private static readonly Queue<string> LogQueue = new Queue<string>();
        private static readonly object LogGate = new object();
        private static bool LogWorkerRunning;

        private static void LogLoop()
        {
            while (true)
            {
                try
                {
                    string batch = null;
                    lock (LogGate)
                    {
                        while (LogQueue.Count == 0) Monitor.Wait(LogGate, 1000);
                        if (LogQueue.Count > 0)
                        {
                            var sb = new StringBuilder();
                            int take = Math.Min(LogQueue.Count, 256);
                            for (int i = 0; i < take; i++) sb.Append(LogQueue.Dequeue());
                            batch = sb.ToString();
                        }
                    }

                    if (string.IsNullOrEmpty(batch)) continue;
                    try { File.AppendAllText(LogPath, batch, Encoding.UTF8); }
                    catch { }
                }
                catch (Exception)
                {
                    // 后台线程抛出去会终止整个 CAD 进程：这里兜住、稍等再继续。
                    try { Thread.Sleep(250); } catch { }
                }
            }
        }
    }
}
