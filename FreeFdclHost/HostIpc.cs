using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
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
            }
            if (lines == null || lines.Count == 0) return;

            NamedPipeClientStream evt = _evt;
            if (evt == null) return;

            var thread = new Thread(delegate ()
            {
                try
                {
                    foreach (string line in lines)
                    {
                        byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
                        evt.Write(bytes, 0, bytes.Length);
                    }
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

        public static void Attach(Dispatcher dispatcher) { _dispatcher = dispatcher; }

        /// <summary>
        /// 热宿主换一张表单前清场：断掉上一张表单的事件管道、丢掉表单引用。
        /// 不清的话，新表单的事件会写到上一张表单已经废掉的管道里。
        /// </summary>
        public static void ResetForNextForm()
        {
            Form = null;
            NamedPipeClientStream evt;
            lock (OutGate)
            {
                // 代次 +1：残留的旧事件自然失效（写之前会核对代次），不再跨表串数据
                _gen++;
                Outbox.Clear();
                _pending = 0;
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
            lock (EvtGate) { _evt = client; }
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
                KeyValuePair<int, string> item;
                lock (OutGate)
                {
                    while (Outbox.Count == 0) Monitor.Wait(OutGate);
                    item = Outbox.Dequeue();
                }

                // 事件管道可能还没连上（CAD 侧刚建窗）：等最多 5s；
                // 期间要是换了表单（代次变了），这条事件直接作废，不能串到下一张表单里
                for (int i = 0; i < 50; i++)
                {
                    int gen;
                    lock (OutGate) { gen = _gen; }
                    if (gen != item.Key || _evt != null) break;
                    Thread.Sleep(100);
                }

                int currentGen;
                lock (OutGate) { currentGen = _gen; }
                if (currentGen != item.Key)
                {
                    lock (OutGate) { _pending--; }
                    continue;
                }

                // 注意：写管道时【不能】持有 EvtGate。
                // CAD 那边没在收的时候写会阻塞，持有锁就把 ResetForNextForm 一起锁死，
                // 表现就是关窗后界面关了、CAD 却收不到回执。
                NamedPipeClientStream evt;
                lock (EvtGate) { evt = _evt; }
                if (evt == null)
                {
                    lock (OutGate) { _pending--; }
                    continue;
                }
                try
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(item.Value + "\n");
                    evt.Write(bytes, 0, bytes.Length);
                    evt.Flush();
                }
                catch (Exception ex)
                {
                    FreePressIde.Fdcl.AutoCAD.FdclSession.Log("事件推送失败：" + ex.Message);
                }
                finally
                {
                    lock (OutGate) { _pending--; }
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
                    switch (prop)
                    {
                        case "value":
                        case "text":
                            form.WriteValue(key, value); return "ok\t1";
                        case "enabled":
                            form.SetEnabled(key, IsOn(value)); return "ok\t1";
                        case "visible":
                            form.SetVisible(key, IsOn(value)); return "ok\t1";
                        case "focus":
                            form.SetFocus(key); return "ok\t1";
                        case "background":
                            form.SetBackColor(key, value); return "ok\t1";
                        default:
                            return "err\tprop";
                    }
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

