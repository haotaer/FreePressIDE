using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using FreePressIde.Fdcl;
using FreePressIde.Fdcl.AutoCAD;

namespace FreeFdclHost
{
    /// <summary>
    /// FDCL 独立界面宿主：把对话框放在自己的进程里渲染，CAD 那边只发请求、收事件。
    /// 这样控件渲染/主题/XAML 出任何问题最多是这个进程退出，AutoCAD 不受影响。
    ///
    /// 用法（由 FreePressIde.Fdcl.dll 自动拉起，一般不手敲）：
    ///   FreeFdclHost.exe &lt;spec.json&gt; &lt;ownerHwnd&gt; &lt;reqPipe&gt; &lt;evtPipe&gt;
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            FdclSession.LogPath = Path.Combine(Path.GetTempPath(), "fdcl-host.log");
            if (args.Length < 4)
            {
                FdclSession.Log("参数不足：spec owner reqPipe evtPipe");
                return 2;
            }

            string specPath = args[0];
            long ownerValue;
            IntPtr owner = long.TryParse(args[1], out ownerValue) ? new IntPtr(ownerValue) : IntPtr.Zero;
            string reqPipe = args[2];
            string evtPipe = args[3];

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += delegate (object s, DispatcherUnhandledExceptionEventArgs e)
            {
                FdclSession.Log("UI 线程未处理异常（已拦下，CAD 不受影响）：" + e.Exception);
                e.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e)
            {
                FdclSession.Log("宿主进程未处理异常：" + e.ExceptionObject);
            };
            app.Startup += delegate
            {
                try
                {
                    Run(specPath, owner, reqPipe, evtPipe, app);
                }
                catch (Exception ex)
                {
                    FdclSession.Log("启动失败：" + ex);
                    app.Shutdown(3);
                }
            };
            app.Run();
            return 0;
        }

        private static void Run(string specPath, IntPtr owner, string reqPipe, string evtPipe, Application app)
        {
            FdclSpec spec = FdclSpec.Load(specPath);
            if (spec.Dialog == null)
            {
                FdclSession.Log("spec 里没有 dialog 节点：" + specPath);
                app.Shutdown(4);
                return;
            }

            // 主题按表单属性走，和进程内完全一致
            if (!string.IsNullOrEmpty(spec.Theme)) spec.Dialog.Set("Theme", spec.Theme);

            string error;
            FdclFormHost form = FdclFormHost.ShowCore(spec.ProjectKey, spec.Format, spec.Dialog, owner, out error);
            if (form == null)
            {
                FdclSession.Log("建窗失败：" + error);
                app.Shutdown(5);
                return;
            }
            HostIpc.Form = form;
            HostIpc.Attach(app.Dispatcher);

            if (!string.IsNullOrEmpty(spec.Title) && form.Window != null) form.Window.Title = spec.Title;
            ApplySize(form, spec);

            foreach (KeyValuePair<string, string> pair in spec.Keys)
            {
                string why;
                if (!form.BindKey(pair.Key, pair.Value, out why))
                    FdclSession.Log("键位无效：" + pair.Key + " → " + pair.Value + "（" + why + "）");
            }

            try { HostIpc.ConnectEvents(evtPipe, 5000); }
            catch (Exception ex) { FdclSession.Log("事件管道连接失败：" + ex.Message); }

            if (form.Window != null)
            {
                form.Window.Closed += delegate { FlushAndQuit(form, app); };
                // 从 CAD 里拉起时必须抢到前台，否则用户会以为没弹
                try
                {
                    form.Window.ShowInTaskbar = true;
                    form.Window.Activate();
                    form.Window.Topmost = true;
                    form.Window.Topmost = false;
                    form.Window.Focus();
                }
                catch (Exception ex) { FdclSession.Log("抢焦点失败：" + ex.Message); }
            }

            HostIpc.Serve(reqPipe);
            HostIpc.SendEvent("*", spec.FormPath, "init");
            FdclSession.Log("宿主就绪：" + spec.FormPath + "，控件 " + form.Tiles.Count + " 个");

            // 调试用：设了 FDCL_HOST_SHOT 就过两秒把窗口渲染成 PNG（自动化验收截图）
            string shot = Environment.GetEnvironmentVariable("FDCL_HOST_SHOT");
            if (!string.IsNullOrEmpty(shot) && form.Window != null)
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                timer.Tick += delegate
                {
                    timer.Stop();
                    try { CaptureWindow(form.Window, shot); }
                    catch (Exception ex) { FdclSession.Log("截图失败：" + ex.Message); }
                };
                timer.Start();
            }
        }

        private static void CaptureWindow(Window window, string path)
        {
            window.UpdateLayout();
            var element = (FrameworkElement)window.Content;
            int w = (int)Math.Ceiling(element.ActualWidth);
            int h = (int)Math.Ceiling(element.ActualHeight);
            if (w <= 0 || h <= 0) return;
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96,
                System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(element);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using (var fs = new FileStream(path, FileMode.Create))
                encoder.Save(fs);
            FdclSession.Log("已截图：" + path + "（" + w + "×" + h + "）");
        }

        private static void ApplySize(FdclFormHost form, FdclSpec spec)
        {
            try
            {
                if (form.Window == null) return;
                double w, h;
                if (double.TryParse(spec.Dialog.GetText("Width"), NumberStyles.Float, CultureInfo.InvariantCulture, out w) && w > 0)
                {
                    form.Window.Width = w;
                    form.Window.SizeToContent = SizeToContent.Manual;
                }
                if (double.TryParse(spec.Dialog.GetText("Height"), NumberStyles.Float, CultureInfo.InvariantCulture, out h) && h > 0)
                {
                    form.Window.Height = h;
                    form.Window.SizeToContent = SizeToContent.Manual;
                }
                form.Window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            catch (Exception ex) { FdclSession.Log("套用窗口尺寸失败：" + ex.Message); }
        }

        /// <summary>关窗：先把所有控件的当前值推回 CAD，再发关闭信号，让 LISP 侧 ui-get 拿得到用户输入。</summary>
        private static void FlushAndQuit(FdclFormHost form, Application app)
        {
            try
            {
                var keys = new List<string>(form.Tiles.Keys);
                foreach (string key in keys)
                {
                    try
                    {
                        form.SyncValue(key);
                        object v = form.ReadValue(key);
                        HostIpc.SendValue(key, v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture));
                    }
                    catch { }
                }
                HostIpc.SendClosed(form.CloseReason ?? "close");
            }
            catch (Exception ex)
            {
                FdclSession.Log("回传最终值失败：" + ex.Message);
            }
            try { app.Dispatcher.BeginInvoke(new Action(delegate { app.Shutdown(0); })); }
            catch { Environment.Exit(0); }
        }

        public static string Describe(FdclControl c)
        {
            return c == null ? "null" : c.DisplayName;
        }
    }
}
