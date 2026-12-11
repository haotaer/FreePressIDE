using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Media.Imaging;
using FreePressIde.Fdcl.AutoCAD;
using FreeFdclHost;

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// 独立宿主进程里的“会话”替身：CAD 版负责派发回 AutoLISP，
    /// 这里统一改成往管道写事件行，由 CAD 侧空闲泵转成 LISP 回调。
    /// </summary>
    internal static class FdclSession
    {
        public static string LogPath = Path.Combine(Path.GetTempPath(), "fdcl-host.log");

        private static readonly System.Collections.Generic.Queue<string> LogQueue =
            new System.Collections.Generic.Queue<string>();
        private static readonly object LogGate = new object();
        private static bool LogWorkerRunning;

        public static void Log(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            string line = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + message + Environment.NewLine;
            lock (LogGate)
            {
                if (LogQueue.Count >= 2000) LogQueue.Dequeue();
                LogQueue.Enqueue(line);
                if (!LogWorkerRunning)
                {
                    LogWorkerRunning = true;
                    var thread = new System.Threading.Thread(LogLoop);
                    thread.IsBackground = true;
                    thread.Name = "fdcl-host-log";
                    thread.Start();
                }
                System.Threading.Monitor.Pulse(LogGate);
            }
        }

        private static void LogLoop()
        {
            while (true)
            {
                string batch = null;
                lock (LogGate)
                {
                    while (LogQueue.Count == 0) System.Threading.Monitor.Wait(LogGate, 1000);
                    if (LogQueue.Count > 0)
                    {
                        var sb = new StringBuilder();
                        int take = Math.Min(LogQueue.Count, 128);
                        for (int i = 0; i < take; i++) sb.Append(LogQueue.Dequeue());
                        batch = sb.ToString();
                    }
                }
                if (string.IsNullOrEmpty(batch)) continue;
                try { File.AppendAllText(LogPath, batch, Encoding.UTF8); }
                catch { }
            }
        }

        public static void DispatchEvent(string handler, string formPath, string closeReason)
        {
            // 事件到达前把控件当前值一并推回 CAD：LISP 回调里的 fdcl:ui-value
            // 可以直接命中缓存，不必每次再走一次同步管道请求，输入密集时响应更跟手。
            try { SendValueSnapshot(handler); }
            catch { }
            HostIpc.SendEvent(handler, formPath, closeReason);
        }

        private static void SendValueSnapshot(string handler)
        {
            FdclFormHost form = HostIpc.Form;
            if (form == null || form.Window == null || !form.Window.IsVisible) return;
            if (!form.Window.Dispatcher.CheckAccess()) return;
            if (string.IsNullOrEmpty(handler) || !handler.StartsWith("c:", StringComparison.OrdinalIgnoreCase)) return;
            int hash = handler.IndexOf('#');
            if (hash <= 2) return;
            int slash = handler.LastIndexOf('/', hash);
            if (slash < 0) return;
            string key = handler.Substring(slash + 1, hash - slash - 1);
            if (string.IsNullOrEmpty(key)) return;
            form.SyncValue(key);
            object value = form.ReadValue(key);
            HostIpc.SendValue(key, value == null ? "" : Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        public static void RemoveForm(FdclFormHost host)
        {
            // 宿主里不需要登记表，窗口关掉就是结束
        }
    }
}

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>宿主进程的图标加载：只按文件路径读，不去翻 CAD 资源里的图片表。</summary>
    internal static class OdclPictures
    {
        public static BitmapSource LoadIcoBest(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.UriSource = new Uri(path, UriKind.Absolute);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch { return null; }
        }
    }
}

