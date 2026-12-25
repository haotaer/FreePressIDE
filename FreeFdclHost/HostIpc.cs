using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FreePressIde.Fdcl;
using FreePressIde.Fdcl.AutoCAD;

namespace FreeFdclHost
{
    /// <summary>
    /// 宿主进程 ↔ CAD 的两条管道：
    ///   req —— CAD 发请求、宿主回结果（一问一答，同步）；
    ///   evt —— 宿主单向推事件（点击/取值变化/关闭 + 最终值），CAD 侧空闲泵转 LISP。
    /// 两条分开是为了避免双向同时写同一个流把行打断。
    /// </summary>
    internal static class HostIpc
    {
        private static NamedPipeClientStream _evt;
        private static readonly object EvtGate = new object();
        private static Dispatcher _dispatcher;

        private static readonly Queue<KeyValuePair<int, string>> Outbox = new Queue<KeyValuePair<int, string>>();
        private static readonly object OutGate = new object();
        private static Thread _writer;
        private static int _pending;

        /// <summary>
        /// 表单代次。每换一张表单 +1：还在排队/正在写的旧事件只属于上一张表单，
        /// 必须丢掉，绝不能串到下一张表单的管道里。
        /// </summary>
        private static int _gen;

        /// <summary>
        /// 关窗前把还没发出去的事件一次写完，最多等 timeoutMs。
        /// 不等就可能出现：CAD 还没收到 "D"（窗口已关闭），宿主已经把事件管道丢掉，
        /// CAD 侧就以为窗口还开着，下次 ui-show 变成去激活一个不存在的窗口。
        /// 写到独立的线程里等，是为了"CAD 那边没在收"时也绝不把 UI 线程钉死。
        /// </summary>
        public static void FlushNow(int timeoutMs)
        {
            List<string> lines = null;
            int gen;
            lock (OutGate)
            {
                gen = _gen;
                if (Outbox.Count > 0)
                {
                    lines = new List<string>();
                    while (Outbox.Count > 0)
                    {
                        KeyValuePair<int, string> item = Outbox.Dequeue();
                        if (item.Key == gen) lines.Add(item.Value);
                    }
                }
                _pending = 0;
                Monitor.PulseAll(OutGate);
            }
            if (lines == null || lines.Count == 0) return;

            NamedPipeClientStream evt = _evt;
            if (evt == null) return;

            var thread = new Thread(delegate ()
            {
                try
                {
                    // 合成一次写入：最终值和关闭信号必须按顺序落在管道里，
                    // 分批 Write/Flush 既慢，又可能在 CAD 侧拆成多次唤醒。
                    var payload = new StringBuilder();
                    foreach (string line in lines) payload.Append(line).Append('\n');
                    byte[] bytes = Encoding.UTF8.GetBytes(payload.ToString());
                    evt.Write(bytes, 0, bytes.Length);
                    evt.Flush();
                }
                catch (Exception ex)
                {
                    // 管道已经被下一次开窗接管/关闭属于正常现象，不当错误报
                    if (!(ex is ObjectDisposedException) && ex.Message.IndexOf("closed pipe", StringComparison.OrdinalIgnoreCase) < 0)
                        FdclSession.Log("关窗前补发事件失败：" + ex.Message);
                }
            });
            thread.IsBackground = true;
            thread.Name = "fdcl-evt-flush";
            thread.Start();
            thread.Join(timeoutMs);
        }

        public static FreePressIde.Fdcl.AutoCAD.FdclFormHost Form;

        /// <summary>宿主进程内的提示/输入模态协议：input 取消时回传该标记，CAD 侧转成 nil。</summary>
        internal const string CancelMarker = "\u0001cancel";

        private static Window _waitWindow;
        private static readonly List<Window> TransientWindows = new List<Window>();

        /// <summary>关掉宿主里的一次性小窗（toast / 等待窗）。换表单或关表单时调用。</summary>
        private static void CloseTransientWindows()
        {
            var list = new List<Window>(TransientWindows);
            TransientWindows.Clear();
            _waitWindow = null;
            foreach (Window w in list)
            {
                try { w.Close(); } catch { }
            }
        }

        private static void CloseWaitWindow()
        {
            Window w = _waitWindow;
            _waitWindow = null;
            if (w == null) return;
            TransientWindows.Remove(w);
            try { w.Close(); } catch { }
        }

        private static Window ActiveOwner(FdclFormHost form)
        {
            Window w = form != null ? form.Window : null;
            return w != null && w.IsVisible ? w : null;
        }

        private static FdclTheme HostTheme(FdclFormHost form)
        {
            FdclTheme theme = form != null ? form.Theme : null;
            return theme ?? FdclTheme.Current;
        }

        private static void TrackTransient(Window window, bool autoRemove = true)
        {
            TransientWindows.Add(window);
            if (autoRemove)
            {
                window.Closed += delegate
                {
                    try { TransientWindows.Remove(window); } catch { }
                    if (ReferenceEquals(_waitWindow, window)) _waitWindow = null;
                };
            }
        }

        /// <summary>右下角提示（宿主进程内显示，不抢焦点，1.8 秒自动消失）。</summary>
        private static void ShowToast(FdclFormHost form, string text, string title)
        {
            FdclTheme theme = HostTheme(form);
            var label = new TextBlock
            {
                Text = text ?? string.Empty,
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(theme.Foreground),
                FontSize = theme.FontSize + 1
            };
            var border = new Border
            {
                Background = new SolidColorBrush(theme.Surface),
                BorderBrush = new SolidColorBrush(theme.Accent),
                BorderThickness = new Thickness(0, 0, 3, 0),
                Padding = new Thickness(14, 10, 14, 10),
                CornerRadius = new CornerRadius(Math.Max(4, theme.Radius)),
                Child = label,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 12,
                    ShadowDepth = 2,
                    Opacity = 0.18
                }
            };
            var window = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ShowInTaskbar = false,
                ShowActivated = false,
                Focusable = false,
                Topmost = true,
                SizeToContent = SizeToContent.WidthAndHeight,
                MaxWidth = 420,
                Title = string.IsNullOrEmpty(title) ? "Fdcl" : title,
                Content = border,
                WindowStartupLocation = WindowStartupLocation.Manual
            };
            var area = SystemParameters.WorkArea;
            window.Left = area.Right - 380;
            window.Top = area.Bottom - 90;
            Window owner = ActiveOwner(form);
            if (owner != null)
            {
                try { window.Owner = owner; } catch { }
            }
            window.Show();
            TrackTransient(window);

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
            timer.Tick += delegate
            {
                timer.Stop();
                try { window.Close(); } catch { }
            };
            timer.Start();
        }

        /// <summary>现代风格提示框（宿主进程内，居中于当前表单）。</summary>
        private static void ShowMessage(FdclFormHost form, string text, string title)
        {
            string caption = string.IsNullOrEmpty(title) ? "Fdcl" : title;
            Window owner = ActiveOwner(form);
            if (owner != null)
                MessageBox.Show(owner, text ?? string.Empty, caption, MessageBoxButton.OK, MessageBoxImage.Information);
            else
                MessageBox.Show(text ?? string.Empty, caption, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        /// <summary>单行输入框（宿主进程内模态）。返回用户输入；取消返回 null。</summary>
        private static string ShowInput(FdclFormHost form, string prompt, string initial)
        {
            FdclTheme theme = HostTheme(form);
            var box = new TextBox { Text = initial ?? string.Empty, MinWidth = 300, Margin = new Thickness(0, 8, 0, 0) };
            theme.Apply(box);

            var ok = new Button { Content = "确定", IsDefault = true, Width = 84, Height = 30, Margin = new Thickness(8, 0, 0, 0) };
            var cancel = new Button { Content = "取消", IsCancel = true, Width = 84, Height = 30, Margin = new Thickness(8, 0, 0, 0), Tag = "secondary" };
            theme.Apply(ok);
            theme.Apply(cancel);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);

            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(new TextBlock { Text = prompt ?? string.Empty, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(theme.Foreground) });
            panel.Children.Add(box);
            panel.Children.Add(buttons);

            var window = new Window
            {
                Title = "Fdcl 输入",
                Content = panel,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                WindowStartupLocation = ActiveOwner(form) != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
            };
            theme.Apply(window);
            Window owner = ActiveOwner(form);
            if (owner != null)
            {
                try { window.Owner = owner; } catch { }
            }
            window.Loaded += delegate { try { box.Focus(); box.SelectAll(); } catch { } };
            bool? result = window.ShowDialog();
            return result == true ? box.Text : null;
        }

        /// <summary>无按钮等待窗（宿主进程内，非激活显示）。</summary>
        private static void ShowWait(FdclFormHost form, string text)
        {
            CloseWaitWindow();
            FdclTheme theme = HostTheme(form);
            var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
            panel.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(text) ? "处理中…" : text,
                Foreground = new SolidColorBrush(theme.Foreground),
                Margin = new Thickness(0, 0, 0, 10)
            });
            panel.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 6, Width = 260 });
            var border = new Border
            {
                Background = new SolidColorBrush(theme.Surface),
                BorderBrush = new SolidColorBrush(theme.Accent),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(Math.Max(4, theme.Radius)),
                Child = panel,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 12,
                    ShadowDepth = 2,
                    Opacity = 0.18
                }
            };
            var window = new Window
            {
                Title = "Fdcl",
                Content = border,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ShowInTaskbar = false,
                ShowActivated = false,
                Topmost = true,
                WindowStartupLocation = WindowStartupLocation.CenterScreen
            };
            Window owner = ActiveOwner(form);
            if (owner != null)
            {
                try
                {
                    window.Owner = owner;
                    window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                }
                catch { }
            }
            window.Show();
            _waitWindow = window;
            TrackTransient(window);
        }

        public static void Attach(Dispatcher dispatcher) { _dispatcher = dispatcher; }

        /// <summary>
        /// 热宿主换一张表单前清场：断掉上一张表单的事件管道、丢掉表单引用。
        /// 不清的话，新表单的事件会写到上一张表单已经废掉的管道里。
        /// </summary>
        public static void ResetForNextForm()
        {
            CloseTransientWindows();
            Form = null;
            NamedPipeClientStream evt;
            lock (OutGate)
            {
                // 代次 +1：残留的旧事件自然失效（写之前会核对代次），不再跨表串数据
                _gen++;
                Outbox.Clear();
                _pending = 0;
                Monitor.PulseAll(OutGate);
            }
            lock (EvtGate)
            {
                evt = _evt;
                _evt = null;
            }
            if (evt == null) return;

            // 管道上可能还有写操作卡着（CAD 没在收），Dispose 会等它；
            // 所以丢到后台去释放，绝不能把关闭流程/UI 线程挂在上面。
            var releaser = new Thread(delegate ()
            {
                try { evt.Dispose(); } catch { }
            });
            releaser.IsBackground = true;
            releaser.Name = "fdcl-evt-release";
            releaser.Start();
        }

        // ---------------- 事件推送 ----------------

        public static void ConnectEvents(string pipeName, int timeoutMs)
        {
            var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.None);
            client.Connect(timeoutMs);
            // 设置连接后唤醒等待中的事件写线程，不再靠 Sleep 轮询（最多省掉 100ms 延迟）
            lock (EvtGate) { _evt = client; }
            lock (OutGate) { Monitor.PulseAll(OutGate); }
        }

        /// <summary>
        /// 同步试连事件管道（短超时）。CAD 侧总是先建好 evt 服务端再拉起宿主，
        /// 所以正常情况 1ms 就连上；连上之后事件顺序、关窗回传都变得确定。
        /// </summary>
        public static bool TryConnectEvents(string pipeName, int timeoutMs)
        {
            try
            {
                ConnectEvents(pipeName, timeoutMs);
                return true;
            }
            catch (Exception ex)
            {
                FdclSession.Log("事件管道同步连接失败（转后台重试）：" + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 后台重试连接事件管道：CAD 侧可能晚几百毫秒才连上，
        /// 以前只试一次（5s）失败就永远没有事件，表现为「点了没反应」。
        /// </summary>
        public static void ConnectEventsInBackground(string pipeName, int attempts, int timeoutMs)
        {
            var thread = new Thread(delegate ()
            {
                for (int i = 0; i < attempts; i++)
                {
                    try
                    {
                        ConnectEvents(pipeName, timeoutMs);
                        return;
                    }
                    catch (Exception ex)
                    {
                        if (i == attempts - 1) FdclSession.Log("事件管道连接失败：" + ex.Message);
                    }
                }
            });
            thread.IsBackground = true;
            thread.Name = "fdcl-evt-connect";
            thread.Start();
        }

        public static void SendEvent(string handler, string formPath, string closeReason)
        {
            Write("E\t" + B64(handler) + "\t" + B64(closeReason) + "\t" + B64(formPath));
            ArmCancelWatchdog(handler);
        }

        /// <summary>
        /// 「取消」类按钮只干一件事：关窗。万一 CAD 侧回调没派出去（命令忙、垫片丢了事件），
        /// 窗口绝不能就此关不掉——1.5 秒还没关，就由宿主自己关，保证用户永远能退出界面。
        /// 只对键名里带 /cancel 的按钮生效，「拾取对象」这种只隐藏的按钮不受影响。
        /// </summary>
        private static void ArmCancelWatchdog(string handler)
        {
            if (string.IsNullOrEmpty(handler)) return;
            if (handler.IndexOf("/cancel#", StringComparison.OrdinalIgnoreCase) < 0) return;
            var t = new Thread(delegate ()
            {
                try
                {
                    Thread.Sleep(1500);
                    FreePressIde.Fdcl.AutoCAD.FdclFormHost form = Form;
                    if (form == null || form.Window == null || !form.Window.IsVisible) return;
                    FdclSession.Log("[host] 取消类按钮 1.5s 未关窗，宿主兜底关闭");
                    Action close = delegate { try { form.Close("cancel"); } catch { } };
                    Dispatcher d = _dispatcher;
                    if (d != null && !d.CheckAccess()) d.BeginInvoke(close); else close();
                }
                catch { }
            });
            t.IsBackground = true;
            t.Name = "fdcl-cancel-watchdog";
            t.Start();
        }

        public static void SendValue(string key, string value)
        {
            Write("V\t" + B64(key) + "\t" + B64(value));
        }

        /// <summary>键盘焦点变化（dcl-GetFocus）：F\t表单路径\t控件 key，不派发回调。</summary>
        public static void SendFocus(string formPath, string key)
        {
            if (string.IsNullOrEmpty(formPath) || string.IsNullOrEmpty(key)) return;
            Write("F\t" + B64(formPath) + "\t" + B64(key));
        }

        public static void SendClosed(string reason)
        {
            Write("D\t" + B64(reason));
        }

        /// <summary>
        /// 事件一律排队交给后台线程发。
        /// 以前直接在调用线程（多数是 UI 线程）写管道：CAD 那边一旦没在收（还在启动、或已经崩了），
        /// 写入就会把 UI 线程钉死，窗口变成"未响应"——看起来像宿主把 CAD 一起拖死了。
        /// </summary>
        private static void Write(string line)
        {
            lock (OutGate)
            {
                Outbox.Enqueue(new KeyValuePair<int, string>(_gen, line));
                _pending++;
                if (_writer == null)
                {
                    _writer = new Thread(WriterLoop);
                    _writer.IsBackground = true;
                    _writer.Name = "fdcl-evt-writer";
                    _writer.Start();
                }
                Monitor.Pulse(OutGate);
            }
        }

        private static void WriterLoop()
        {
            while (true)
            {
                string payload;
                int gen;
                int dequeued = 0;
                lock (OutGate)
                {
                    while (Outbox.Count == 0) Monitor.Wait(OutGate);

                    // 丢掉上一张表单残留的事件（代次已变），只打包当前表单的一批。
                    // 一次突发的 V+E（值快照 + 事件）往往同一时刻入队，合并成一次写/一次 Flush，
                    // 避免每个事件各做一次系统调用 —— 输入密集时宿主界面更跟手。
                    while (Outbox.Count > 0 && Outbox.Peek().Key != _gen)
                    {
                        Outbox.Dequeue();
                        dequeued++;
                    }
                    if (Outbox.Count == 0)
                    {
                        if (dequeued > 0) { _pending -= dequeued; if (_pending < 0) _pending = 0; }
                        continue;
                    }

                    gen = _gen;
                    var sb = new StringBuilder();
                    while (Outbox.Count > 0 && dequeued < 512)
                    {
                        KeyValuePair<int, string> queued = Outbox.Dequeue();
                        dequeued++;
                        if (queued.Key != gen) continue;
                        sb.Append(queued.Value).Append('\n');
                    }
                    if (sb.Length == 0)
                    {
                        if (dequeued > 0) { _pending -= dequeued; if (_pending < 0) _pending = 0; }
                        continue;
                    }
                    payload = sb.ToString();
                    _pending -= dequeued;
                    if (_pending < 0) _pending = 0;
                }

                // 事件管道可能还没连上（CAD 侧刚建窗）：等最多 5s；
                // 期间 ConnectEvents / ResetForNextForm 会唤醒，不再死睡 100ms。
                bool aborted = false;
                for (int i = 0; i < 50; i++)
                {
                    int currentGen;
                    NamedPipeClientStream connected;
                    lock (OutGate) { currentGen = _gen; }
                    lock (EvtGate) { connected = _evt; }
                    if (currentGen != gen) { aborted = true; break; }
                    if (connected != null) break;
                    lock (OutGate) { Monitor.Wait(OutGate, 100); }
                }
                if (aborted) continue;

                int writeGen;
                lock (OutGate) { writeGen = _gen; }
                if (writeGen != gen) continue;   // 表单已经换了：这批旧事件作废，不能串表

                // 注意：写管道时【不能】持有 EvtGate。
                // CAD 那边没在收的时候写会阻塞，持有锁就把 ResetForNextForm 一起锁死，
                // 表现就是关窗后界面关了、CAD 却收不到回执。
                NamedPipeClientStream evt;
                lock (EvtGate) { evt = _evt; }
                if (evt == null) continue;
                try
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(payload);
                    evt.Write(bytes, 0, bytes.Length);
                    evt.Flush();
                }
                catch (Exception ex)
                {
                    FreePressIde.Fdcl.AutoCAD.FdclSession.Log("事件推送失败：" + ex.Message);
                }
            }
        }

        public static string B64(string text)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(text ?? string.Empty));
        }

        public static string UnB64(string text)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(text ?? string.Empty)); }
            catch { return string.Empty; }
        }

        // ---------------- 请求处理 ----------------

        public static void Serve(string pipeName)
        {
            Serve(pipeName, true);
        }

        /// <summary>
        /// 起请求管道线程。keepWaiting=true 时断开后继续等下一个连接（一次性宿主）；
        /// keepWaiting=false 时 CAD 一断开线程就退出（热宿主每次 open 都是新管道名，不会泄漏线程）。
        /// </summary>
        public static void Serve(string pipeName, bool keepWaiting)
        {
            var thread = new Thread(delegate ()
            {
                while (true)
                {
                    try
                    {
                        using (var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                                   PipeTransmissionMode.Byte, PipeOptions.None))
                        {
                            server.WaitForConnection();
                            using (var reader = new System.IO.StreamReader(server, Encoding.UTF8))
                            using (var writer = new System.IO.StreamWriter(server, new UTF8Encoding(false)))
                            {
                                writer.AutoFlush = true;
                                string line;
                                while ((line = reader.ReadLine()) != null)
                                {
                                    string reply = Handle(line);
                                    writer.WriteLine(reply);
                                }
                            }
                        }
                        if (!keepWaiting) return;
                    }
                    catch (Exception ex)
                    {
                        FreePressIde.Fdcl.AutoCAD.FdclSession.Log("请求管道异常：" + ex.Message);
                        Thread.Sleep(200);
                    }
                }
            });
            thread.IsBackground = true;
            thread.Name = "fdcl-req";
            thread.Start();
        }

        private static string Handle(string line)
        {
            try
            {
                string[] parts = line.Split('\t');
                string cmd = parts.Length > 0 ? parts[0] : "";
                if (cmd == "ping") return "ok\t1";

                if (_dispatcher == null) return "err\tno-dispatcher";

                return _dispatcher.Invoke(new Func<string>(delegate () { return Execute(cmd, parts); }),
                                          DispatcherPriority.Send);
            }
            catch (Exception ex)
            {
                return "err\t" + B64(ex.Message);
            }
        }

        private static string Execute(string cmd, string[] parts)
        {
            var form = Form;
            if (form == null) return "err\tno-form";

            switch (cmd)
            {
                case "stats":
                    return "ok\t" + B64(form.Tiles.Count + "|" + (form.Window != null && form.Window.IsVisible ? "1" : "0"));

                case "get":
                {
                    if (parts.Length < 3) return "err\targs";
                    string key = UnB64(parts[1]);
                    string prop = UnB64(parts[2]);
                    if (prop == "enabled") return "ok\t" + B64(form.IsTileEnabled(key) ? "1" : "0");
                    if (prop == "visible") return "ok\t" + B64(form.IsTileVisible(key) ? "1" : "0");
                    if (prop == "value" || prop == "text")
                    {
                        form.SyncValue(key);
                        object v = form.ReadValue(key);
                        return "ok\t" + B64(v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture));
                    }
                    return "err\tprop";
                }

                case "set":
                {
                    if (parts.Length < 4) return "err\targs";
                    string key = UnB64(parts[1]);
                    string prop = UnB64(parts[2]);
                    string value = UnB64(parts[3]);
                    // 统一走 FdclFormHost.SetProperty（与进程内模式同一套属性口径：
                    // value/text、enabled、visible、focus、background、foreground/color、
                    // fontsize、tooltip、title；做不到的返回 err prop，CAD 侧回 nil）。
                    return form.SetProperty(key, prop, value) ? "ok\t1" : "err\tprop";
                }

                case "progress":
                {
                    // fdcl:ui-progress：独立宿主模式下进度条只活在宿主里，CAD 侧没有 ProgressBar 可写，
                    // 必须把值发过来。值域 0-100，宿主按范围夹紧。
                    if (parts.Length < 3) return "err\targs";
                    string key = UnB64(parts[1]);
                    double value;
                    if (!double.TryParse(UnB64(parts[2]), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                        return "err\tvalue";
                    var bar = form.Tile(key) as System.Windows.Controls.ProgressBar;
                    if (bar == null) return "err\tno-progress-tile";
                    if (value < 0) value = 0;
                    if (value > 100) value = 100;
                    if (bar.Maximum < 100) bar.Maximum = 100;
                    bar.Value = value;
                    return "ok\t1";
                }

                case "items":
                {
                    // items \t key \t 选中索引 \t 选项1 \t 选项2 …
                    if (parts.Length < 3) return "err\targs";
                    string key = UnB64(parts[1]);
                    int index;
                    if (!int.TryParse(UnB64(parts[2]), NumberStyles.Integer, CultureInfo.InvariantCulture, out index)) index = -1;
                    var items = new List<string>();
                    for (int i = 3; i < parts.Length; i++) items.Add(UnB64(parts[i]));
                    return form.SetItems(key, items, index) ? "ok\t1" : "err\tno-items-tile";
                }

                case "grid":
                {
                    if (parts.Length < 4) return "err\targs";
                    string key = UnB64(parts[1]);
                    string cols = UnB64(parts[2]);
                    string rows = UnB64(parts[3]);
                    var grid = form.Tile(key) as DataGrid;
                    if (grid == null) return "err\tno-tile";
                    var table = new DataTable();
                    foreach (string c in (cols ?? string.Empty).Split('|'))
                        table.Columns.Add(string.IsNullOrEmpty(c) ? "列" : c);
                    if (!string.IsNullOrEmpty(rows))
                    {
                        foreach (string line in rows.Split('\n'))
                        {
                            string[] cells = line.Split('|');
                            var values = new object[table.Columns.Count];
                            for (int i = 0; i < values.Length; i++)
                                values[i] = i < cells.Length ? cells[i] : string.Empty;
                            table.Rows.Add(values);
                        }
                    }
                    grid.AutoGenerateColumns = table.Columns.Count > 0;
                    grid.ItemsSource = table.DefaultView;
                    return "ok\t1";
                }

                case "tree":
                {
                    if (parts.Length < 3) return "err\targs";
                    string key = UnB64(parts[1]);
                    string flat = UnB64(parts[2]);
                    var tree = form.Tile(key) as TreeView;
                    if (tree == null) return "err\tno-tile";
                    tree.Items.Clear();
                    if (string.IsNullOrEmpty(flat)) return "ok\t1";
                    var stack = new List<TreeViewItem>();
                    foreach (string raw in flat.Split('\n'))
                    {
                        string line = raw;
                        if (line.Length == 0) continue;
                        int depth = 0;
                        int tab = line.IndexOf('\t');
                        if (tab > 0 && int.TryParse(line.Substring(0, tab), out depth))
                            line = line.Substring(tab + 1);
                        var item = new TreeViewItem { Header = line, IsExpanded = true };
                        if (depth > 0 && stack.Count >= depth) stack[depth - 1].Items.Add(item);
                        else tree.Items.Add(item);
                        while (stack.Count > depth) stack.RemoveAt(stack.Count - 1);
                        stack.Add(item);
                    }
                    return "ok\t1";
                }

                case "snapshot":
                {
                    // snapshot \t 过滤键（\u001f 分隔，空=全部带值控件）
                    // 返回：每项 B64(key)\u001fB64(value)，记录间 \u001e
                    string filterText = parts.Length > 1 ? UnB64(parts[1]) : string.Empty;
                    string[] filter = string.IsNullOrEmpty(filterText)
                        ? new string[0]
                        : filterText.Split('\u001f');
                    var pairs = new List<KeyValuePair<string, string>>();
                    if (filter.Length > 0)
                    {
                        foreach (string key in filter)
                        {
                            if (string.IsNullOrEmpty(key) || !form.Tiles.ContainsKey(key)) continue;
                            form.SyncValue(key);
                            object raw = form.ReadValue(key);
                            if (raw == null) continue;
                            pairs.Add(new KeyValuePair<string, string>(key,
                                Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty));
                        }
                    }
                    else
                    {
                        var keys = new List<string>();
                        CollectValueKeys(form.Dialog, keys);
                        foreach (string key in keys)
                        {
                            if (!form.Tiles.ContainsKey(key)) continue;
                            form.SyncValue(key);
                            object raw = form.ReadValue(key);
                            if (raw == null) continue;
                            pairs.Add(new KeyValuePair<string, string>(key,
                                Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty));
                        }
                    }
                    var payload = new StringBuilder();
                    foreach (KeyValuePair<string, string> p in pairs)
                    {
                        if (payload.Length > 0) payload.Append('\u001e');
                        payload.Append(B64(p.Key)).Append('\u001f').Append(B64(p.Value));
                    }
                    return "ok\t" + B64(payload.ToString());
                }

                case "restore":
                {
                    // 每个参数一条 key\u001fvalue
                    int applied = 0;
                    for (int i = 1; i < parts.Length; i++)
                    {
                        string rec = UnB64(parts[i]);
                        int sep = rec.IndexOf('\u001f');
                        if (sep <= 0) continue;
                        string key = rec.Substring(0, sep);
                        string value = rec.Substring(sep + 1);
                        if (!form.Tiles.ContainsKey(key)) continue;
                        form.WriteValue(key, value);
                        applied++;
                    }
                    return "ok\t" + B64(applied.ToString(CultureInfo.InvariantCulture));
                }

                case "batch":
                {
                    // 每个参数一条 op\u001fkey\u001fprop\u001fvalue
                    int applied = 0;
                    for (int i = 1; i < parts.Length; i++)
                    {
                        string[] f = UnB64(parts[i]).Split('\u001f');
                        if (f.Length < 2) continue;
                        string op = f[0], key = f[1];
                        string prop = f.Length > 2 ? f[2] : string.Empty;
                        string value = f.Length > 3 ? f[3] : string.Empty;
                        if (string.IsNullOrEmpty(key) || !form.Tiles.ContainsKey(key)) continue;
                        switch (op)
                        {
                            case "set":
                                if (prop.Length > 0 && form.SetProperty(key, prop, value)) applied++;
                                break;
                            case "value":
                                form.WriteValue(key, value);
                                applied++;
                                break;
                            case "progress":
                            {
                                double v;
                                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) break;
                                var bar = form.Tile(key) as System.Windows.Controls.ProgressBar;
                                if (bar == null) break;
                                if (v < 0) v = 0;
                                if (v > 100) v = 100;
                                if (bar.Maximum < 100) bar.Maximum = 100;
                                bar.Value = v;
                                applied++;
                                break;
                            }
                        }
                    }
                    return "ok\t" + B64(applied.ToString(CultureInfo.InvariantCulture));
                }

                case "bounds":
                {
                    // 窗口几何读写：bounds \t get / bounds \t set \t L \t T \t W \t H \t state
                    if (form.Window == null) return "err\tno-window";
                    if (parts.Length < 2) return "err\targs";
                    string action = UnB64(parts[1]);
                    Window w = form.Window;
                    if (action == "get")
                    {
                        int state = (int)w.WindowState;
                        Rect b = w.WindowState == WindowState.Normal
                            ? new Rect(w.Left, w.Top, w.Width, w.Height)
                            : w.RestoreBounds;
                        if (b.IsEmpty || double.IsNaN(b.Width) || double.IsNaN(b.Height) || b.Width <= 0 || b.Height <= 0)
                            return "err\tno-bounds";
                        string text = string.Format(CultureInfo.InvariantCulture, "{0:0.##},{1:0.##},{2:0.##},{3:0.##},{4}",
                            b.Left, b.Top, b.Width, b.Height, state);
                        return "ok\t" + B64(text);
                    }
                    if (action == "set")
                    {
                        if (parts.Length < 7) return "err\targs";
                        double left, top, width, height;
                        int state = 0;
                        if (!double.TryParse(UnB64(parts[2]), NumberStyles.Float, CultureInfo.InvariantCulture, out left)
                            || !double.TryParse(UnB64(parts[3]), NumberStyles.Float, CultureInfo.InvariantCulture, out top)
                            || !double.TryParse(UnB64(parts[4]), NumberStyles.Float, CultureInfo.InvariantCulture, out width)
                            || !double.TryParse(UnB64(parts[5]), NumberStyles.Float, CultureInfo.InvariantCulture, out height))
                            return "err\tvalue";
                        int.TryParse(UnB64(parts[6]), NumberStyles.Integer, CultureInfo.InvariantCulture, out state);
                        if (width <= 0 || height <= 0 || double.IsNaN(width) || double.IsNaN(height)) return "err\tvalue";
                        double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
                        double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
                        if (vw > 0 && vh > 0)
                        {
                            if (width > vw) width = vw;
                            if (height > vh) height = vh;
                            if (width < 120) width = 120;
                            if (height < 60) height = 60;
                            if (left + width < vl + 80) left = vl + 80;
                            if (left > vl + vw - 80) left = vl + vw - 80;
                            if (top < vt) top = vt;
                            if (top > vt + vh - 60) top = vt + vh - 60;
                        }
                        if (w.SizeToContent != SizeToContent.Manual) w.SizeToContent = SizeToContent.Manual;
                        w.WindowStartupLocation = WindowStartupLocation.Manual;
                        if (w.WindowState != WindowState.Normal) w.WindowState = WindowState.Normal;
                        w.Left = left;
                        w.Top = top;
                        w.Width = width;
                        w.Height = height;
                        if (state == (int)WindowState.Maximized) w.WindowState = WindowState.Maximized;
                        return "ok\t1";
                    }
                    return "err\targs";
                }

                case "file":
                {
                    string mode = parts.Length > 1 ? UnB64(parts[1]) : "open";
                    string title = parts.Length > 2 ? UnB64(parts[2]) : string.Empty;
                    string filter = parts.Length > 3 ? UnB64(parts[3]) : string.Empty;
                    string initial = parts.Length > 4 ? UnB64(parts[4]) : string.Empty;
                    string picked = PickFile(form, mode, title, filter, initial);
                    return "ok\t" + B64(picked ?? string.Empty);
                }

                case "theme":
                {
                    if (parts.Length < 2) return "err\targs";
                    string name = UnB64(parts[1]);
                    try
                    {
                        var theme = FreePressIde.Fdcl.FdclTheme.Parse(name);
                        form.Theme = theme;
                        if (form.Window != null)
                        {
                            theme.Apply(form.Window);
                            Style sb = theme.StyleFor("ScrollBar");
                            if (sb != null)
                                form.Window.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = sb;
                        }
                        return "ok\t" + B64(name);
                    }
                    catch (Exception ex) { return "err\t" + B64(ex.Message); }
                }

                case "toast":
                {
                    if (parts.Length < 2) return "err\targs";
                    string text = UnB64(parts[1]);
                    string title = parts.Length > 2 ? UnB64(parts[2]) : "";
                    ShowToast(form, text, title);
                    return "ok\t1";
                }

                case "message":
                {
                    if (parts.Length < 2) return "err\targs";
                    string text = UnB64(parts[1]);
                    string title = parts.Length > 2 ? UnB64(parts[2]) : "";
                    ShowMessage(form, text, title);
                    return "ok\t1";
                }

                case "input":
                {
                    if (parts.Length < 2) return "err\targs";
                    string prompt = UnB64(parts[1]);
                    string initial = parts.Length > 2 ? UnB64(parts[2]) : "";
                    string value = ShowInput(form, prompt, initial);
                    return value == null ? "ok\t" + B64(CancelMarker) : "ok\t" + B64(value);
                }

                case "wait":
                {
                    string text = parts.Length > 1 ? UnB64(parts[1]) : "";
                    ShowWait(form, text);
                    return "ok\t1";
                }

                case "waitend":
                    CloseWaitWindow();
                    return "ok\t1";

                case "key":
                {
                    if (parts.Length < 3) return "err\targs";
                    string spec = UnB64(parts[1]);
                    string target = UnB64(parts[2]);
                    string error;
                    return form.BindKey(spec, target, out error) ? "ok\t1" : "err\t" + B64(error);
                }

                case "timer":
                {
                    int ms;
                    if (parts.Length < 2 || !int.TryParse(UnB64(parts[1]), NumberStyles.Integer, CultureInfo.InvariantCulture, out ms)) ms = 500;
                    return form.StartTimer(ms) ? "ok\t1" : "err\tno-window";
                }

                case "stoptimer":
                    form.StopTimer();
                    return "ok\t1";

                case "close":
                {
                    string reason = parts.Length > 1 ? UnB64(parts[1]) : "close";
                    form.Close(string.IsNullOrEmpty(reason) ? "close" : reason);
                    CloseTransientWindows();
                    return "ok\t1";
                }

                case "title":
                {
                    if (form.Window == null) return "err\tno-window";
                    return "ok\t" + B64(form.Window.Title);
                }

                case "activate":
                    if (form.Window != null)
                    {
                        FdclSession.Log("[host] activate");
                        try { if (!form.Window.IsVisible) form.Window.Show(); } catch { }
                        try { form.Window.Activate(); } catch { }
                    }
                    return "ok\t1";

                // 只隐藏，不销毁：窗口、控件、已填的值、已绑的键位全部留着，
                // 供「拾取对象」这种"先躲开让用户去图上点"的场景用，回来时 ui-show 一下就复原。
                case "hide":
                    if (form.Window != null)
                    {
                        FdclSession.Log("[host] hide");
                        try { form.Window.Hide(); } catch { }
                    }
                    return "ok\t1";

                case "loaded":
                    return "ok\t" + B64(form.Tiles.Count.ToString(CultureInfo.InvariantCulture));
            }
            return "err\tunknown-command";
        }

        /// <summary>按模型布局顺序收集带值控件的键（快照口径与 CAD 侧一致）。</summary>
        private static void CollectValueKeys(FdclControl root, List<string> keys)
        {
            if (root == null) return;
            if (!string.IsNullOrEmpty(root.Key) && root.Type != FdclControlType.Dialog
                && FdclFormHost.IsValueControlType(root.Type))
                keys.Add(root.Key);
            foreach (FdclControl c in root.Children) CollectValueKeys(c, keys);
        }

        private sealed class Win32Owner : System.Windows.Forms.IWin32Window
        {
            public IntPtr Handle { get; private set; }

            public Win32Owner(Window owner)
            {
                if (owner == null) return;
                try { Handle = new System.Windows.Interop.WindowInteropHelper(owner).Handle; }
                catch { }
            }
        }

        /// <summary>宿主进程内弹系统文件/目录对话框（模态到当前表单；用户不选返回空串）。</summary>
        private static string PickFile(FdclFormHost form, string mode, string title, string filter, string initial)
        {
            string dir = string.Empty, file = string.Empty;
            if (!string.IsNullOrEmpty(initial))
            {
                try
                {
                    string s = initial.Trim();
                    if (Directory.Exists(s)) dir = s;
                    else if (File.Exists(s)) { dir = Path.GetDirectoryName(s) ?? string.Empty; file = Path.GetFileName(s); }
                    else { file = Path.GetFileName(s); dir = Path.GetDirectoryName(s) ?? string.Empty; }
                }
                catch { }
            }
            Window owner = ActiveOwner(form);
            try
            {
                if (mode == "folder")
                {
                    using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
                    {
                        dlg.Description = string.IsNullOrEmpty(title) ? "选择文件夹" : title;
                        dlg.ShowNewFolderButton = true;
                        if (!string.IsNullOrEmpty(dir)) dlg.SelectedPath = dir;
                        bool picked = owner != null
                            ? dlg.ShowDialog(new Win32Owner(owner)) == System.Windows.Forms.DialogResult.OK
                            : dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK;
                        return picked ? dlg.SelectedPath : string.Empty;
                    }
                }
                if (mode == "save")
                {
                    var dlg = new Microsoft.Win32.SaveFileDialog
                    {
                        Title = string.IsNullOrEmpty(title) ? "保存" : title,
                        Filter = string.IsNullOrEmpty(filter) ? "所有文件|*.*" : filter,
                        InitialDirectory = dir,
                        FileName = file,
                        OverwritePrompt = true
                    };
                    bool? ok = owner != null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
                    return ok == true ? dlg.FileName : string.Empty;
                }
                var open = new Microsoft.Win32.OpenFileDialog
                {
                    Title = string.IsNullOrEmpty(title) ? "打开" : title,
                    Filter = string.IsNullOrEmpty(filter) ? "所有文件|*.*" : filter,
                    InitialDirectory = dir,
                    FileName = file,
                    CheckFileExists = true,
                    Multiselect = false
                };
                bool? openOk = owner != null ? open.ShowDialog(owner) : open.ShowDialog();
                return openOk == true ? open.FileName : string.Empty;
            }
            catch (Exception ex)
            {
                FreePressIde.Fdcl.AutoCAD.FdclSession.Log("file 对话框失败：" + ex.Message);
                return string.Empty;
            }
        }

        private static bool IsOn(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            if (value == "1") return true;
            bool b;
            return bool.TryParse(value, out b) && b;
        }

        private static int ParseInt(string value, int fallback)
        {
            int n;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : fallback;
        }
    }
}

