using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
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
    ///
    /// 热宿主（省掉每次开窗的进程/WPF 冷启动，界面秒开）：
    ///   FreeFdclHost.exe --warm &lt;warmPipe&gt; &lt;cadPid&gt;
    /// 之后 CAD 通过 warmPipe 发 "open \t spec \t owner \t reqPipe \t evtPipe" 复用这个进程；
    /// 窗口关掉后进程继续待命，直到 CAD 退出（看门狗发现 owner 进程没了就自己退）。
    /// </summary>
    internal static class Program
    {
        private static Application _app;
        private static bool _warm;
        private static string _warmPipe;
        private static int _ownerPid;

        [STAThread]
        private static int Main(string[] args)
        {
            FdclSession.LogPath = Path.Combine(Path.GetTempPath(), "fdcl-host.log");

            string specPath = null, reqPipe = null, evtPipe = null;
            IntPtr owner = IntPtr.Zero;

            if (args.Length >= 2 && string.Equals(args[0], "--warm", StringComparison.OrdinalIgnoreCase))
            {
                _warm = true;
                _warmPipe = args[1];
                if (args.Length > 2) int.TryParse(args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out _ownerPid);
                FdclSession.Log("热宿主启动：warm=" + _warmPipe + " cadPid=" + _ownerPid);
            }
            else
            {
                if (args.Length < 4)
                {
                    FdclSession.Log("参数不足：spec owner reqPipe evtPipe");
                    return 2;
                }
                specPath = args[0];
                long ownerValue;
                owner = long.TryParse(args[1], out ownerValue) ? new IntPtr(ownerValue) : IntPtr.Zero;
                reqPipe = args[2];
                evtPipe = args[3];
            }

            _app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            _app.DispatcherUnhandledException += delegate (object s, DispatcherUnhandledExceptionEventArgs e)
            {
                FdclSession.Log("UI 线程未处理异常（已拦下，CAD 不受影响）：" + e.Exception);
                e.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e)
            {
                FdclSession.Log("宿主进程未处理异常：" + e.ExceptionObject);
            };
            _app.Startup += delegate
            {
                try
                {
                    if (_warm) StartWarmLoop();
                    else Run(specPath, owner, reqPipe, evtPipe, _app);
                }
                catch (Exception ex)
                {
                    FdclSession.Log("启动失败：" + ex);
                    _app.Shutdown(3);
                }
            };
            _app.Run();
            return 0;
        }

        // ---------------- 热宿主 ----------------

        private static void StartWarmLoop()
        {
            var thread = new Thread(delegate ()
            {
                while (true)
                {
                    try
                    {
                        using (var server = new NamedPipeServerStream(_warmPipe, PipeDirection.InOut, 1,
                                   PipeTransmissionMode.Byte, PipeOptions.None))
                        {
                            server.WaitForConnection();
                            using (var reader = new StreamReader(server, Encoding.UTF8))
                            using (var writer = new StreamWriter(server, new UTF8Encoding(false)) { AutoFlush = true })
                            {
                                string line;
                                while ((line = reader.ReadLine()) != null)
                                {
                                    string[] parts = line.Split('\t');
                                    string cmd = parts.Length > 0 ? parts[0] : "";
                                    if (cmd == "ping") { writer.WriteLine("ok\t1"); continue; }
                                    if (cmd == "quit")
                                    {
                                        writer.WriteLine("ok\t1");
                                        try { _app.Dispatcher.BeginInvoke(new Action(delegate { _app.Shutdown(0); })); }
                                        catch { Environment.Exit(0); }
                                        return;
                                    }
                                    if (cmd == "open" && parts.Length >= 4)
                                    {
                                        string spec = HostIpc.UnB64(parts[1]);
                                        long ownValue;
                                        long.TryParse(HostIpc.UnB64(parts[2]), out ownValue);
                                        string req = HostIpc.UnB64(parts[3]);
                                        string evt = parts.Length > 4 ? HostIpc.UnB64(parts[4]) : "";
                                        string error = null;
                                        bool ran = false;
                                        // 建窗必须在 UI 线程跑，建完立刻返回（窗口是非模态的）。
                                        // 加 8 秒上限：UI 线程万一被别的东西顶住了，也要给 CAD 一个明确的
                                        // 答复（err），而不是让命令管道跟着一起卡死。
                                        try
                                        {
                                            _app.Dispatcher.Invoke(DispatcherPriority.Send, TimeSpan.FromSeconds(8),
                                                new Action(delegate
                                                {
                                                    ran = true;
                                                    try
                                                    {
                                                        HostIpc.ResetForNextForm();
                                                        Run(spec, new IntPtr(ownValue), req, evt, _app);
                                                    }
                                                    catch (Exception ex)
                                                    {
                                                        error = ex.Message;
                                                        FdclSession.Log("热宿主开窗失败：" + ex);
                                                    }
                                                }));
                                        }
                                        catch (Exception ex)
                                        {
                                            error = "界面线程调用失败：" + ex.Message;
                                            FdclSession.Log("热宿主开窗异常：" + ex);
                                        }
                                        if (!ran && error == null) error = "界面线程 8 秒无响应";
                                        writer.WriteLine(error == null ? "ok\t1" : "err\t" + HostIpc.B64(error));
                                        continue;
                                    }
                                    writer.WriteLine("err\tunknown-command");
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        FdclSession.Log("热宿主命令管道异常：" + ex.Message);
                        Thread.Sleep(200);
                    }
                }
            });
            thread.IsBackground = true;
            thread.Name = "fdcl-warm";
            thread.Start();

            // CAD 没了就自己退，别留僵尸进程
            var watch = new Thread(delegate ()
            {
                if (_ownerPid <= 0) return;
                while (true)
                {
                    Thread.Sleep(1500);
                    try
                    {
                        System.Diagnostics.Process.GetProcessById(_ownerPid);
                    }
                    catch
                    {
                        FdclSession.Log("CAD 进程已退出，热宿主自行退出。");
                        Environment.Exit(0);
                    }
                }
            });
            watch.IsBackground = true;
            watch.Name = "fdcl-warm-watch";
            watch.Start();
        }

        private static void Run(string specPath, IntPtr owner, string reqPipe, string evtPipe, Application app)
        {
            FdclSpec spec = FdclSpec.Load(specPath);
            if (spec.Dialog == null)
            {
                FdclSession.Log("spec 里没有 dialog 节点：" + specPath);
                if (_warm) throw new InvalidOperationException("spec 里没有 dialog 节点");
                app.Shutdown(4);
                return;
            }

            // 主题按表单属性走，和进程内完全一致
            if (!string.IsNullOrEmpty(spec.Theme)) spec.Dialog.Set("Theme", spec.Theme);

            // 请求管道先立起来：CAD 侧能立刻连上，再在 "loaded" 上等窗口建完。
            // 反过来（先建窗再立管道）会让 CAD 在冷启动时误判超时，回落出第二个窗口。
            HostIpc.Attach(app.Dispatcher);
            HostIpc.Serve(reqPipe, !_warm);

            string error;
            FdclFormHost form = FdclFormHost.ShowCore(spec.ProjectKey, spec.Format, spec.Dialog, owner, out error);
            if (form == null)
            {
                FdclSession.Log("建窗失败：" + error);
                if (_warm) throw new InvalidOperationException(error ?? "建窗失败");
                app.Shutdown(5);
                return;
            }
            HostIpc.Form = form;

            if (!string.IsNullOrEmpty(spec.Title) && form.Window != null) form.Window.Title = spec.Title;
            ApplySize(form, spec);

            foreach (KeyValuePair<string, string> pair in spec.Keys)
            {
                string why;
                if (!form.BindKey(pair.Key, pair.Value, out why))
                    FdclSession.Log("键位无效：" + pair.Key + " → " + pair.Value + "（" + why + "）");
            }

            // 事件管道：先同步试连（CAD 早已建好服务端，通常 1ms 就连上），
            // 连不上再交给后台重试，绝不因为等事件管道把窗口推迟显示。
            if (!HostIpc.TryConnectEvents(evtPipe, 800))
                HostIpc.ConnectEventsInBackground(evtPipe, 120, 500);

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

            // 热宿主：这张表单结束但进程留着待命，下次开窗就不用再等 WPF 冷启动
            if (_warm)
            {
                // 先把「最终值 + 关闭」写进管道，再拆事件管道；顺序反了 CAD 会以为窗还开着
                HostIpc.FlushNow(600);
                HostIpc.ResetForNextForm();
                FdclSession.Log("表单已关闭，热宿主回到待命。");
                return;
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
