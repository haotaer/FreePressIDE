using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using FreePressIde.Fdcl;

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// 独立界面宿主（FreeFdclHost.exe）的连接对象。
    /// CAD 这边只保留表单数据与回调，窗体和控件全部活在宿主进程里，
    /// 渲染异常最多把宿主打死，AutoCAD 本体不受影响。
    /// </summary>
    internal sealed class FdclIpcForm
    {
        public string FormKey;
        public string FormPath;
        public string ProjectKey;
        public string FormName;

        /// <summary>这张表单是在热宿主里开的（关窗后进程继续待命，不能杀它）。</summary>
        public bool Warm;

        public Process Process;
        public NamedPipeClientStream Req;
        public StreamReader ReqReader;
        public StreamWriter ReqWriter;
        public NamedPipeServerStream EvtServer;

        // ---- 常驻回执读线程（性能） ----
        // 以前每个请求都 new Thread + ManualResetEventSlim 去等一行回执；界面上 ui-set / ui-get /
        // ui-progress 这类高频小请求一秒几十次，线程创建本身就是主要开销。
        // 现在每张表单一个常驻读线程，但它是「按需读」：请求方先写完整一行，再唤醒它去 ReadLine。
        // 不能让它一直阻塞在 ReadLine 上——net48 的管道流同一时刻只容许一个阻塞 I/O，
        // 一直挂着读会让下一次写入卡死（实测第二条请求就再也写不出去）。
        // ReqIo 把同一张表单的请求串行化（管道是一问一答，不能并发写）。
        public readonly object ReqIo = new object();
        public readonly object ReqGate = new object();
        public string ReplyLine;
        public bool ReplyReady;
        public bool ReplyClosed;
        /// <summary>请求方已写完一行，允许读线程去读回执。</summary>
        public bool ReadWanted;
        /// <summary>表单释放，读线程退出。</summary>
        public bool StopPump;
        /// <summary>回执读线程已结束（宿主管道断了/被拆了）——之后所有请求立刻返回 nil，不再白等超时。</summary>
        public bool ReplyDead;
        public Exception ReplyError;
        public Thread ReplyThread;

        public volatile bool Closed;
        public string CloseReason;
        public int TileCount;

        public readonly Dictionary<string, string> FinalValues =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>宿主播过来的最终值（表单还开着时也会来）。</summary>
        public event Action<string, string> ValueReceived;

        /// <summary>宿主窗口关闭（或进程退出）。</summary>
        public event Action<string> ClosedEvent;

        /// <summary>
        /// 宿主是否还活着。高频路径（ui-set / ui-get / ui-progress / ui-value）每次都会查，
        /// 所以进程退出探测缓存 250ms：Closed/ReplyDead 已经是即时信号，真正需要
        /// Process.HasExited 系统调用的场景只用来兜底"宿主没发关闭事件就没了"。
        /// </summary>
        public bool IsAlive
        {
            get
            {
                if (Closed || ReplyDead) return false;
                Process p = Process;
                if (p == null) return false;
                int now = Environment.TickCount;
                int last = _exitProbeTick;
                if (last != 0 && unchecked(now - last) >= 0 && unchecked(now - last) < 250)
                    return _exitProbeAlive;
                bool alive;
                try { alive = !p.HasExited; }
                catch { alive = false; }
                _exitProbeAlive = alive;
                _exitProbeTick = now;
                return alive;
            }
        }

        private int _exitProbeTick;
        private bool _exitProbeAlive;

        public void RaiseValue(string key, string value)
        {
            try { FinalValues[key] = value; } catch { }
            Action<string, string> handler = ValueReceived;
            if (handler == null) return;
            // 订阅方在后台读线程上执行：任何异常都不能逃出线程（托管未处理异常会直接终止 CAD 进程）。
            Delegate[] list = handler.GetInvocationList();
            for (int i = 0; i < list.Length; i++)
            {
                try { ((Action<string, string>)list[i])(key, value); }
                catch (Exception ex) { FdclSession.Log("ValueReceived 处理异常（已拦下）：" + ex.Message); }
            }
        }

        public void RaiseClosed(string reason)
        {
            if (Closed) return;
            Closed = true;
            CloseReason = reason;
            Action<string> handler = ClosedEvent;
            if (handler == null) return;
            Delegate[] list = handler.GetInvocationList();
            for (int i = 0; i < list.Length; i++)
            {
                try { ((Action<string>)list[i])(reason); }
                catch (Exception ex) { FdclSession.Log("ClosedEvent 处理异常（已拦下）：" + ex.Message); }
            }
        }

        public void Dispose()
        {
            // 只摘引用，真正的关闭丢到后台：管道 Dispose 在还有阻塞中的读写时会等，
            // 放在 CAD 主线程上就是"界面没了、CAD 卡住"。
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { lock (ReqGate) { StopPump = true; Monitor.PulseAll(ReqGate); } } catch { }
            StreamWriter w = ReqWriter;
            StreamReader r = ReqReader;
            NamedPipeClientStream req = Req;
            NamedPipeServerStream evt = EvtServer;
            ReqWriter = null;
            ReqReader = null;
            Req = null;
            EvtServer = null;

            try
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { if (w != null) w.Dispose(); } catch { }
                    try { if (r != null) r.Dispose(); } catch { }
                    try { if (req != null) req.Dispose(); } catch { }
                    try { if (evt != null) evt.Dispose(); } catch { }
                });
            }
            catch { }
        }

        private int _disposed;
    }

    /// <summary>
    /// FDCL 进程隔离层：写 spec.json → 拉起 FreeFdclHost.exe → 双向管道。
    /// 宿主起不来（被安全软件拦、路径不对）时自动退回进程内显示，保证不丢功能。
    /// </summary>
    internal static class FdclIpc
    {
        /// <summary>true=对话框放独立进程（默认），false=老行为（CAD 进程内建 WPF 窗口）。</summary>
        public static bool Enabled = true;

        private static readonly List<FdclIpcForm> Live = new List<FdclIpcForm>();
        private static readonly object Gate = new object();
        private static int _seq;
        private static bool _pumpHooked;

        // ---------------- 热宿主（一次启动，反复开窗） ----------------
        //
        // 冷启动一次 FreeFdclHost.exe 要 1s 左右（进程 + WPF 初始化），用户感知就是"进界面卡"。
        // 这里让一个宿主进程常驻待命：CAD 通过 warm 管道发 open，宿主直接建窗，实测 100~200ms。
        private static NamedPipeClientStream _warm;
        private static StreamReader _warmReader;
        private static StreamWriter _warmWriter;
        private static Process _warmProc;
        private static readonly object WarmGate = new object();
        private static readonly object WarmIo = new object();
        private static volatile bool _warmBusy;
        private static volatile bool _warmStarting;

        public static string WarmPipeName
        {
            get { return "fdcl-warm-" + Process.GetCurrentProcess().Id; }
        }

        /// <summary>热宿主是否已连上（诊断/自检用）。</summary>
        public static bool WarmReady
        {
            get { lock (WarmGate) { return _warm != null && _warm.IsConnected; } }
        }

        /// <summary>
        /// 预先拉起热宿主。命令一开始就调用（例如选样板圆之前），等真正开窗时它已经好了，
        /// 用户看到的就是"秒开"。不阻塞，重复调用无副作用。
        /// </summary>
        public static void Prewarm()
        {
            if (!Enabled) return;
            lock (WarmGate)
            {
                if (_warm != null && _warm.IsConnected) return;
                if (_warmStarting) return;
                _warmStarting = true;
            }

            var thread = new Thread(delegate ()
            {
                try
                {
                    string exe = HostExePath;                    if (!File.Exists(exe))
                    {
                        FdclSession.Log("预热门：找不到宿主 " + exe);
                        return;
                    }

                    var info = new ProcessStartInfo(exe)
                    {
                        Arguments = "--warm \"" + WarmPipeName + "\" "
                                    + Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture),
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WorkingDirectory = Path.GetDirectoryName(exe)
                    };

                    Process proc = null;
                    try { proc = Process.Start(info); }
                    catch (Exception ex) { FdclSession.Log("预热宿主启动失败：" + ex.Message); return; }
                    if (proc == null) return;

                    var client = new NamedPipeClientStream(".", WarmPipeName, PipeDirection.InOut, PipeOptions.None);
                    for (int i = 0; i < 120; i++)
                    {
                        try { client.Connect(100); break; }
                        catch { if (proc.HasExited) break; }
                    }
                    if (!client.IsConnected)
                    {
                        FdclSession.Log("预热宿主未连上（放弃，下次开窗走冷启动）");
                        try { if (!proc.HasExited) proc.Kill(); } catch { }
                        return;
                    }

                    lock (WarmGate)
                    {
                        _warm = client;
                        _warmProc = proc;
                        _warmReader = new StreamReader(client, Encoding.UTF8);
                        _warmWriter = new StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true };
                    }
                    FdclSession.Log("热宿主就绪 pid=" + proc.Id + "，之后开窗走热路径");
                }
                catch (Exception ex)
                {
                    FdclSession.Log("预热异常：" + ex.Message);
                }
                finally
                {
                    _warmStarting = false;
                }
            });
            thread.IsBackground = true;
            thread.Name = "fdcl-prewarm";
            try { thread.Start(); }
            catch (Exception ex)
            {
                _warmStarting = false;
                FdclSession.Log("预热线程启动失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 让热宿主开一张表单；不可用就返回 false，调用方回落到冷启动。
        /// 关键点：发完 open 立刻返回，**不等回执**。宿主的回执在历史上出现过多分钟不到的
        /// 情况（CAD 就那样一直忙住），而真正的「窗建好了」信号是 req 管道上的 loaded。
        /// 所以这里只负责把活派下去，成败交给后面带超时的 req 连接 + loaded 轮询来判定。
        /// </summary>
        private static bool TryWarmOpen(string specPath, long owner, string reqPipe, string evtPipe)
        {
            // 锁只等 300ms：释放热宿主的那条线程偶尔会忙，等不到就直接冷启动，
            // 绝不能让 CAD 主线程挂在 lock 上（这就是"第二次执行命令 CAD 卡死"的原因）。
            if (!Monitor.TryEnter(WarmIo, 300))
            {
                FdclSession.Log("热宿主锁被占用（300ms），本次改走冷启动");
                return false;
            }
            try
            {
                if (_warm == null || _warmWriter == null || _warmBusy) return false;
                _warmWriter.WriteLine("open\t" + B64(specPath) + "\t" + B64(owner.ToString(CultureInfo.InvariantCulture))
                                      + "\t" + B64(reqPipe) + "\t" + B64(evtPipe));
                _warmBusy = true;   // 从这一刻起这个宿主归这张表单，直到它关窗
                FdclSession.Log("热宿主 open 已下发（不等回执），req=" + reqPipe);
                return true;
            }
            catch (Exception ex)
            {
                FdclSession.Log("热宿主开窗异常：" + ex.Message);
                return false;
            }
            finally
            {
                Monitor.Exit(WarmIo);
            }
        }

        /// <summary>这张表单结束：热宿主回到待命。drop=true 表示连接已经不可信，直接放弃这个宿主。</summary>
        private static void ReleaseWarm(bool drop)
        {
            _warmBusy = false;
            if (drop) DropWarm();
        }

        /// <summary>
        /// 放弃热宿主。要点：摘字段 + 关管道 + 杀进程全都不在调用线程上阻塞。
        /// 以前这里在 lock 里同步 warm.Dispose()，管道上有阻塞读写时 Dispose 会一直等，
        /// 于是锁被占死，下一次开窗在 lock (WarmIo) 上无限等 —— CAD 就这么卡死了。
        /// </summary>
        private static void DropWarm()
        {
            NamedPipeClientStream warm = null;
            Process proc = null;
            StreamReader reader = null;
            StreamWriter writer = null;

            bool locked = Monitor.TryEnter(WarmIo, 300);
            try
            {
                warm = _warm;
                proc = _warmProc;
                reader = _warmReader;
                writer = _warmWriter;
                _warm = null;
                _warmReader = null;
                _warmWriter = null;
                _warmProc = null;
            }
            finally
            {
                if (locked) Monitor.Exit(WarmIo);
            }
            if (!locked) FdclSession.Log("热宿主释放时锁忙，已先摘掉引用，清理转后台");

            try
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { if (writer != null) writer.Dispose(); } catch { }
                    try { if (reader != null) reader.Dispose(); } catch { }
                    try { if (warm != null) warm.Dispose(); } catch { }
                    try { if (proc != null && !proc.HasExited) proc.Kill(); } catch { }
                });
            }
            catch { }
        }

        public static string HostExePath
        {
            get
            {
                // 宿主是 net8 的独立 exe，三平台共用一份，部署在 IDE 根目录：
                //   D:\FreePressIDE\FreeFdclHost.exe
                // 而中望 / 浩辰的插件在更深一层（D:\FreePressIDE\cad\zwcad\、cad\gstarcad\），
                // 所以从本目录开始逐级往上找，最多三层。
                string dir = null;
                try { dir = Path.GetDirectoryName(typeof(FdclIpc).Assembly.Location); } catch { }
                if (string.IsNullOrEmpty(dir)) dir = AppDomain.CurrentDomain.BaseDirectory;

                const string HostName = "FreeFdclHost.exe";
                string current = (dir ?? ".").TrimEnd('\\', '/');
                string local = Path.Combine(current, HostName);
                if (File.Exists(local))
                {
                    return local;
                }

                for (int level = 0; level < 3; level++)
                {
                    try
                    {
                        string parent = Path.GetDirectoryName(current);
                        if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
                        {
                            break;
                        }
                        current = parent;
                        string candidate = Path.Combine(current, HostName);
                        if (File.Exists(candidate))
                        {
                            return candidate;
                        }
                    }
                    catch { break; }
                }

                return local;
            }
        }

        // ---------------- 启动 ----------------

        /// <summary>
        /// 建一张表单的界面。先试热宿主（快）；热宿主出任何问题就把它丢掉，冷启动再来一次，
        /// 而不是直接把"打不开界面"甩给用户。两次都失败才返回 null。
        /// </summary>
        public static FdclIpcForm Start(FdclIpcForm seed, FdclControl dialog,
                                        IList<KeyValuePair<string, string>> keys,
                                        IList<string[]> handlers,
                                        out string error)
        {
            FdclIpcForm form = null;
            try { form = StartOnce(seed, dialog, keys, handlers, true, out error); }
            catch (Exception ex)
            {
                error = ex.Message;
                FdclSession.Log("独立界面启动异常：" + ex);
                // 启动中途失败时把残留资源收干净，但绝不能让异常或半开进程拖累 CAD。
                try { seed.Dispose(); } catch { }
                if (!seed.Warm)
                {
                    try { if (seed.Process != null && !seed.Process.HasExited) seed.Process.Kill(); } catch { }
                }
                try { ReleaseWarm(true); } catch { }
            }
            if (form != null) return form;
            if (!seed.Warm) return null;      // 没走热路径、冷启动也失败了：不再重试

            FdclSession.Log("热宿主这条路失败（" + error + "），丢掉它改走冷启动");
            try { DropWarm(); } catch { }
            var again = new FdclIpcForm
            {
                FormKey = seed.FormKey,
                FormPath = seed.FormPath,
                ProjectKey = seed.ProjectKey,
                FormName = seed.FormName
            };
            try { return StartOnce(again, dialog, keys, handlers, false, out error); }
            catch (Exception ex) { error = ex.Message; FdclSession.Log("冷启动也异常：" + ex); return null; }
        }

        private static FdclIpcForm StartOnce(FdclIpcForm seed, FdclControl dialog,
                                       IList<KeyValuePair<string, string>> keys,
                                       IList<string[]> handlers,
                                       bool allowWarm,
                                       out string error)
        {
            error = null;
            string exe = HostExePath;
            if (!File.Exists(exe))
            {
                error = "找不到独立界面宿主：" + exe;
                return null;
            }

            int seq = Interlocked.Increment(ref _seq);
            string reqPipe = "fdcl-req-" + Process.GetCurrentProcess().Id + "-" + seq;
            string evtPipe = "fdcl-evt-" + Process.GetCurrentProcess().Id + "-" + seq;
            var clock = Stopwatch.StartNew();

            string dir = Path.Combine(Path.GetTempPath(), "fdcl-ipc");
            Directory.CreateDirectory(dir);
            string specPath = Path.Combine(dir, "form-" + seq + ".json");
            File.WriteAllText(specPath, BuildSpec(seed, dialog, keys, handlers), new UTF8Encoding(false));
            FdclSession.Log("[start] spec 已写 " + specPath + "，" + clock.ElapsedMilliseconds + "ms");

            long owner = 0;
            try { owner = AcApp.MainWindow != null ? AcApp.MainWindow.Handle.ToInt64() : 0; } catch { }
            FdclSession.Log("[start] owner 句柄 " + owner + "，" + clock.ElapsedMilliseconds + "ms");

            // 事件管道先建好，宿主一起来就能连上。缓冲区给大一点：
            // 宿主那边是"发完就走"，万一 CAD 忙不过来，也更不容易把宿主的写操作堵住。
            var evtServer = new NamedPipeServerStream(evtPipe, PipeDirection.In, 1,
                PipeTransmissionMode.Byte, PipeOptions.None, 65536, 65536);
            FdclSession.Log("[start] evt 管道已建 " + evtPipe + "，" + clock.ElapsedMilliseconds + "ms");

            Process process = null;
            // 热宿主已经在跑就直接让它开窗：省掉进程启动 + WPF 初始化的 1 秒左右冷启动
            bool warm = allowWarm && TryWarmOpen(specPath, owner, reqPipe, evtPipe);
            if (warm)
            {
                process = _warmProc;
                seed.Warm = true;
            }
            else
            {
                var info = new ProcessStartInfo(exe)
                {
                    Arguments = "\"" + specPath + "\" " + owner.ToString(CultureInfo.InvariantCulture)
                                + " \"" + reqPipe + "\" \"" + evtPipe + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(exe)
                };

                try { process = Process.Start(info); }
                catch (Exception ex)
                {
                    error = "启动宿主失败：" + ex.Message;
                    try { evtServer.Dispose(); } catch { }
                    return null;
                }
                if (process == null)
                {
                    error = "启动宿主失败：进程未创建";
                    try { evtServer.Dispose(); } catch { }
                    return null;
                }
            }
            seed.Process = process;
            seed.EvtServer = evtServer;

            // 请求管道：宿主会先立管道再建窗，所以这里能很快连上；
            // 建窗慢（几十个控件 + 主题）也只影响后面等 "loaded" 的时间，不会误判成启动失败。
            var req = new NamedPipeClientStream(".", reqPipe, PipeDirection.InOut, PipeOptions.None);
            seed.Req = req;
            bool connected = false;
            int tries = warm ? 16 : 48;                  // 热宿主几毫秒就该连上，卡住就 4 s 收手
            for (int i = 0; i < tries && !connected; i++)
            {
                try
                {
                    req.Connect(250);
                    connected = true;
                }
                catch (Exception)
                {
                    if (process != null && process.HasExited) break;
                }
            }
            if (!connected)
            {
                error = "连接宿主超时（宿主可能已退出）";
                FdclSession.Log("请求管道连接失败 warm=" + warm + "，pid=" + (process != null ? process.Id : 0));
                if (!seed.Warm) { try { if (process != null) process.Kill(); } catch { } }
                seed.Dispose();
                ReleaseWarm(true);
                return null;
            }

            seed.ReqReader = new StreamReader(req, Encoding.UTF8);
            seed.ReqWriter = new StreamWriter(req, new UTF8Encoding(false)) { AutoFlush = true };

            // 常驻回执读线程：从这一刻起 req 管道上的每一行都由它读走并唤醒等待方，
            // 后续请求不再为「等一行回执」新建线程。
            StartReplyPump(seed, "fdcl-rpl-" + seq);

            FdclSession.Log("[start] spec/evt/req 就绪，warm=" + warm + "，" + clock.ElapsedMilliseconds + "ms");
            // 管道流不支持 ReadTimeout（.NET 会抛 InvalidOperationException），
            // 所以「等宿主建窗」不靠读超时，改用一个看门狗线程兜底：到点没就绪就杀宿主，
            // 管道一断，阻塞中的 ReadLine 立刻返回 null，CAD 主线程不会被挂住。

            // 事件读取线程要在等就绪之前就位：宿主建完窗会马上连事件管道，晚一步它就超时了。
            var evtThread = new Thread(delegate () { ReadEvents(seed); });
            evtThread.IsBackground = true;
            evtThread.Name = "fdcl-evt-" + seq;
            evtThread.Start();

            var readyGate = new ManualResetEventSlim(false);
            var watchdog = new Thread(delegate ()
            {
                try
                {
                    if (readyGate.Wait(15000)) return;
                    // 热宿主是整个进程共用的，超时也不能杀它，只当这张表单失败
                    if (!seed.Warm && process != null) process.Kill();
                }
                catch { }
            });
            watchdog.IsBackground = true;
            watchdog.Name = "fdcl-watch-" + seq;
            watchdog.Start();

            // 等宿主把窗建完（几十个控件 + 主题要几秒）。等不到就放弃，绝不在发现宿主还活着时
            // 又回落成进程内窗口 —— 那样会同时出现两个窗，关掉一个像是"自动重开"。
            // 轮询间隔压到 20ms：宿主一就绪 CAD 立刻返回，不再白等 250ms 的睡眠。
            string ready = null;
            var waited = Stopwatch.StartNew();
            long budget = seed.Warm ? 8000 : 12000;
            while (ready == null && waited.ElapsedMilliseconds < budget)
            {
                if (seed.Closed) break;
                if (process != null && process.HasExited) break;
                ready = Request(seed, "loaded");
                if (ready == null) Thread.Sleep(20);
            }
            readyGate.Set();
            if (ready == null)
            {
                error = "宿主未在限定时间内就绪";
                FdclSession.Log("等 loaded 超时 warm=" + seed.Warm + "，已等 " + waited.ElapsedMilliseconds + "ms");
                if (!seed.Warm) { try { if (process != null) process.Kill(); } catch { } }
                seed.Dispose();
                ReleaseWarm(true);
                return null;
            }

            string stats = Request(seed, "stats");
            int count;
            if (stats != null && int.TryParse(stats.Split('|')[0], out count)) seed.TileCount = count;

            // 热宿主开出来的表单：宿主窗口一关就要把宿主放回待命，否则下一张表单没得用
            if (seed.Warm) seed.ClosedEvent += delegate { ReleaseWarm(false); };

            lock (Gate) { Live.Add(seed); }
            HookPump();

            FdclSession.Log("独立界面已启动：" + seed.FormPath + "，控件 " + seed.TileCount
                            + " 个，宿主 pid=" + (process != null ? process.Id : 0)
                            + (seed.Warm ? "（热宿主）" : "（冷启动）")
                            + "，耗时 " + clock.ElapsedMilliseconds + "ms");
            return seed;
        }

        // ---------------- 事件 ----------------

        private static void ReadEvents(FdclIpcForm form)
        {
            try
            {
                form.EvtServer.WaitForConnection();
                using (var reader = new StreamReader(form.EvtServer, Encoding.UTF8))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        string[] parts = line.Split('\t');
                        if (parts.Length == 0) continue;
                        switch (parts[0])
                        {
                            case "E":
                                Enqueue(parts.Length > 1 ? UnB64(parts[1]) : null,
                                        parts.Length > 2 ? UnB64(parts[2]) : null,
                                        form.FormPath);
                                break;
                            case "V":
                                if (parts.Length > 2) form.RaiseValue(UnB64(parts[1]), UnB64(parts[2]));
                                break;
                            case "F":
                                // 焦点变化（dcl-GetFocus）：只记账，不进事件队列、不触发 LISP 回调
                                if (parts.Length > 2) FdclSession.SetFocus(UnB64(parts[1]), UnB64(parts[2]));
                                break;
                            case "D":
                                try { FdclSession.ClearFocus(form.FormPath); } catch { }
                                form.RaiseClosed(parts.Length > 1 ? UnB64(parts[1]) : "close");
                                Reap(form);
                                break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                FdclSession.Log("事件通道断开：" + ex.Message);
            }
            finally
            {
                // 后台线程的最后一段也不能抛：这里任何未捕获异常都会直接带走 CAD 进程。
                try { if (!form.Closed) form.RaiseClosed("host-gone"); } catch { }
                try { Reap(form); } catch { }
            }
        }

private static readonly Queue<string[]> Pending = new Queue<string[]>();
        private static readonly object PendingGate = new object();

        private static void Enqueue(string handler, string reason, string formPath)
        {
            if (string.IsNullOrEmpty(handler)) return;
            lock (PendingGate)
            {
                Pending.Enqueue(new[] { handler, reason ?? "", formPath ?? "" });
                if (Pending.Count > 500) Pending.Dequeue();
                _hasPending = true;
            }
        }

        private static volatile bool _hasPending;
        private static IntPtr _pumpTimer;
        private static TimerProc _pumpTimerProc;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetTimer(IntPtr hWnd, IntPtr nIDEvent, uint uElapse, TimerProc lpTimerFunc);

        private delegate void TimerProc(IntPtr hWnd, uint uMsg, IntPtr nIDEvent, uint dwTime);

        /// <summary>
        /// WM_TIMER 跑在 CAD 主线程。AutoCAD 的 Idle 事件在 CAD 失去焦点时会被拖到 2 秒一次，
        /// 光靠它，用户点了按钮要等两秒才有反应（看起来就是「点击没用」）。
        /// 这里加一条 120ms 的主线程节拍，只用于把攒下的事件派发出去。
        /// </summary>
        private static void OnPumpTimer(IntPtr hWnd, uint uMsg, IntPtr id, uint time)
        {
            if (!_hasPending) return;
            try { Drain(); } catch (Exception ex) { try { FdclSession.Log("节拍泵异常：" + ex.Message); } catch { } }
        }

        private static void HookPump()
        {
            if (_pumpHooked) return;
            try
            {
                // 绝不在 Document.CommandEnded/CommandCancelled/CommandFailed 里发命令：
                // 那是 CAD 自己的命令收尾回调，在里面 SendStringToExecute 会把主线程锁死。
                // 事件只由 Idle 和下面的 120ms 节拍泵派发。
                AcApp.Idle += delegate { SafeDrain(); };
                try
                {
                    _pumpTimerProc = OnPumpTimer;
                    _pumpTimer = SetTimer(IntPtr.Zero, IntPtr.Zero, 120, _pumpTimerProc);
                }
                catch (Exception ex) { FdclSession.Log("节拍泵挂载失败（退化为 Idle 泵）：" + ex.Message); }
                _pumpHooked = true;
            }
            catch (Exception ex)
            {
                FdclSession.Log("空闲泵挂载失败（仍可用 fdcl:ui-pump 手动泵）：" + ex.Message);
            }
        }

        /// <summary>空闲泵/节拍泵里的保留壳：任何异常只记日志，绝不逃回 CAD 消息循环。</summary>
        private static void SafeDrain()
        {
            try { Drain(); }
            catch (Exception ex)
            {
                // 日志本身也是异步队列，不会阻塞空闲泵；同一条错误不重复刷。
                if (Environment.TickCount - _lastDrainErrorLog > 2000)
                {
                    _lastDrainErrorLog = Environment.TickCount;
                    FdclSession.Log("空闲泵异常（已拦下）：" + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }

        private static int _lastDrainErrorLog;

        /// <summary>
        /// 把一个回调请求排进队列，等 CAD 空闲时再真正发出去。
        /// ui-show / ui-close 这些 LISP 函数是在 LISP 执行当中被调用的，
        /// 这时候直接 SendStringToExecute 等于在 LISP 里递归发命令：
        /// 文本会滞留进输入流、LISP 一直算「活动」、后面的点击全被挡住。
        /// </summary>
        public static void Post(string handler, string formPath, string closeReason)
        {
            if (string.IsNullOrEmpty(handler)) return;
            Enqueue(handler, closeReason, formPath);
        }

        /// <summary>诊断：CMDACTIVE 位、待发事件数、还活着的表单数。</summary>
        public static string Diagnose()
        {
            int flags = CommandFlags();
            int pending;
            lock (PendingGate) pending = Pending.Count;
            return "CMDACTIVE=" + flags + "，待发事件=" + pending;
        }

        /// <summary>把宿主推来的事件转成 LISP 回调；只在 CAD 主线程跑。</summary>
        public static int Drain()
        {
            // 99% 的 Idle 回调发生时队列是空的：先看一眼队列就走，不去查 CMDACTIVE。
            // 以前每次 Idle 都 GetSystemVariable("CMDACTIVE")，空闲时也在反复跨 CAD 接口，
            // 反而让 CAD 的界面循环显得黏。
            lock (PendingGate)
            {
                if (Pending.Count == 0) return 0;
            }

            // 命令正在跑（例如正卡在 entsel 提示里）时不能往命令行塞 LISP，
            // 否则 CAD 会报「无法重复进入 LISP」，那一次点击还会丢掉。
            // 这里先原地等着，等命令结束后的空闲再把事件发出去。
            int flags = CurrentCommandFlags();
            bool lispOnly = flags != 0 && (flags & ~32) == 0;
            if (flags != 0)
            {
                bool stale = false;
                lock (PendingGate)
                {
                    if (Pending.Count > 0)
                    {
                        if (_firstPendingTick == 0) _firstPendingTick = Environment.TickCount;
                        // 只有当「LISP 活动位」赖着不走、而且我们最近没发过命令时才硬发。
                        // 刚发过命令还带 32，几乎可以肯定那条命令正停在 entsel 之类的提示上，
                        // 这时候再往输入流塞文本，就会把提示喂坏（*无效选择* / 无法重复进入 LISP）。
                        bool noRecentDispatch = Environment.TickCount - _lastDispatchTick > 10000;
                        stale = lispOnly && noRecentDispatch
                                && Environment.TickCount - _firstPendingTick > 1500;
                        if (!stale)
                        {
                            // 这个日志以前每次 Idle 都写，命令一忙就刷满磁盘并反过来拖慢界面；
                            // 现在 2 秒最多留一条。
                            if (Environment.TickCount - _lastDeferLog > 2000)
                            {
                                _lastDeferLog = Environment.TickCount;
                                FdclSession.Log("事件延后（CMDACTIVE=" + flags + "，待发 " + Pending.Count + " 条）");
                            }
                            return 0;
                        }
                        FdclSession.Log("CMDACTIVE 只剩 LISP 位（32）且已等 "
                                        + (Environment.TickCount - _firstPendingTick) + "ms，按空闲处理");
                    }
                }
            }

            // 一次空闲只发一条，而且两条之间至少隔 250ms：
            // SendStringToExecute 只是把文本塞进输入流，命令要过一会儿才真正开跑，
            // 这期间 CMDACTIVE 还是 0。不隔开的话，第二条文本会被第一条命令的提示吃掉
            // （「*无效选择*」「无法重复进入 LISP」都是这么来的）。
            int since = Environment.TickCount - _lastDispatchTick;
            if (since >= 0 && since < 250) return 0;

            string[] item = null;
            lock (PendingGate)
            {
                if (Pending.Count > 0)
                {
                    item = Pending.Dequeue();
                    if (Pending.Count == 0) { _firstPendingTick = 0; _hasPending = false; }
                }
                else _hasPending = false;
            }
            if (item == null) return 0;

            string one;
            try
            {
                one = TranslateHandler(item[0]);
            }
            catch (Exception ex)
            {
                FdclSession.Log("事件翻译失败 " + item[0] + "：" + ex.Message);
                return 1;
            }
            if (one == null)
            {
                // 没注册过的控件/事件：静默丢掉，绝不进 LISP。但要留痕，否则
                // "点了没反应"没法查（多半是 ui-show 之后才 ui-on，登记表里没有）。
                // 通用鼠标事件会大量到达，同一条只记一次，避免日志反过来拖慢界面。
                if (_ignoredEvents.Count < 64 && _ignoredEvents.Add(item[0]))
                    FdclSession.Log("事件无对应回调，已忽略：" + item[0]);
                return 1;
            }

            // 一次空闲只发一条：发出去的命令会自己占用命令状态，下一条等下一个空窗口。
            // 这样即使用户连点，也不会有一串命令同时压在输入流里。
            try
            {
                _lastDispatchTick = Environment.TickCount;
                FdclSession.Log("派发 " + one);
                FdclSession.DispatchEvent(one, item[2], item[1]);
            }
            catch (Exception ex)
            {
                FdclSession.Log("事件派发失败 " + item[0] + "：" + ex.Message);
            }
            return 1;
        }

        private static int _firstPendingTick;
        private static int _lastDispatchTick;

        /// <summary>
        /// CMDACTIVE 缓存：命令忙时（Pending 非空且 CMDACTIVE!=0）Idle 会很密，
        /// 没必要每个 Idle 都去问一次 CAD；25ms 内复用上一次的"忙"结论。
        /// 空闲时立刻失效重查，不影响派发及时性。
        /// </summary>
        private static int CurrentCommandFlags()
        {
            int now = Environment.TickCount;
            if (_flagCheckedTick != 0)
            {
                int age = unchecked(now - _flagCheckedTick);
                if (age >= 0 && age < 25) return _lastFlagValue;
            }
            int flags = CommandFlags();
            if (flags != 0)
            {
                _lastFlagValue = flags;
                _flagCheckedTick = now;
            }
            else
            {
                _lastFlagValue = 0;
                _flagCheckedTick = 0;
            }
            return flags;
        }

        private static int _flagCheckedTick;
        private static int _lastFlagValue;

        private static int _lastDeferLog;
        private static readonly HashSet<string> _ignoredEvents =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 当前是否有命令/LISP/对话框在路上。用 CMDACTIVE 位标志（16=LISP，8=对话框，
        /// 1/2/4=命令/透明命令/脚本），为 0 才是真空闲。
        /// 注意别用 CMDNAMES 判：命令结束后它的值不可靠，会把事件一直卡住（点按钮全无反应），
        /// 然后等用户重跑命令、卡在 entsel 提示时才放出去，又炸成"无法重复进入 LISP"。
        /// </summary>
        private static int CommandFlags()
        {
            try
            {
                object v = AcApp.GetSystemVariable("CMDACTIVE");
                if (v == null) return 0;
                return Convert.ToInt32(v, CultureInfo.InvariantCulture);
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// 宿主里构建器用的是 "c:项目/表单/键#OnClicked" 这种 ODCL 命名，
        /// CAD 这边只认用户 fdcl:ui-on 注册的函数名，所以把事件名换成注册用的短名。
        /// </summary>
        private static string TranslateHandler(string handler)
        {
            if (!handler.StartsWith("c:", StringComparison.OrdinalIgnoreCase)) return handler;
            int hash = handler.IndexOf('#');
            if (hash < 0) return null;
            string suffix = handler.Substring(hash).ToLowerInvariant();
            string eventName;
            switch (suffix)
            {
                case "#onclicked": eventName = "click"; break;
                case "#onselchanged": eventName = "select"; break;
                case "#ondblclicked": eventName = "dblclick"; break;
                case "#oneditchanged": eventName = "change"; break;
                case "#onscroll": eventName = "scroll"; break;
                case "#onbuttonclicked": eventName = "buttonclick"; break;
                case "#onsize": eventName = "size"; break;
                case "#onmove": eventName = "move"; break;
                case "#onmousemove": eventName = "mousemove"; break;
                case "#onmouseentered": eventName = "mouseentered"; break;
                case "#onmousemovedoff": eventName = "mousemovedoff"; break;
                case "#onmousedown": eventName = "mousedown"; break;
                case "#onmouseup": eventName = "mouseup"; break;
                case "#onmousewheel": eventName = "mousewheel"; break;
                case "#onmousedblclick": eventName = "mousedblclick"; break;
                case "#onrightclick": eventName = "rightclick"; break;
                case "#onrightdblclick": eventName = "rightdblclick"; break;
                case "#onkeydown": eventName = "keydown"; break;
                case "#onkeyup": eventName = "keyup"; break;
                case "#onsetfocus": eventName = "setfocus"; break;
                case "#onkillfocus": eventName = "killfocus"; break;
                case "#oncolumnclick": eventName = "columnclick"; break;
                case "#onnodeclicked": eventName = "nodeclicked"; break;
                case "#onitemexpanded": eventName = "itemexpanded"; break;
                case "#onitemexpanding": eventName = "itemexpanding"; break;
                case "#onitemcollapsed": eventName = "itemcollapsed"; break;
                case "#ondropdown": eventName = "dropdown"; break;
                case "#onchanged": eventName = "changed"; break;
                case "#onreturnpressed": eventName = "returnpressed"; break;
                case "#onscrolled": eventName = "scrolled"; break;
                case "#onsplittermove": eventName = "splittermove"; break;
                case "#onpaint": eventName = "paint"; break;
                case "#ontimer": eventName = "timer"; break;
                case "#ondragndropbegin": eventName = "dragndropbegin"; break;
                case "#ondragndropallowbegin": eventName = "dragndropallowbegin"; break;
                case "#ondragndropallowdrop": eventName = "dragndropallowdrop"; break;
                case "#ondragndropfromcontrol": eventName = "dragndropfromcontrol"; break;
                case "#ondragndropfromother": eventName = "dragndropfromother"; break;
                case "#ondragndroptoautocad": eventName = "dragndroptoautocad"; break;
                case "#onoptionsapply": eventName = "optionsapply"; break;
                case "#onoptionscancel": eventName = "optionscancel"; break;
                case "#onoptionsok": eventName = "optionsok"; break;
                // 窗体级：关闭/初始化
                case "#onclose":
                case "#onclosed":
                    eventName = "close"; break;
                // OnCancelClose 是"用户试图关闭窗口"的通知事件，和 OnClose（已关闭）是两回事。
                // 以前并进 "close"：注册给 close 的回调在每次点 X 时都会按"正要关闭"被调一次，
                // 语义错位。现在独立成 cancelclose，用户可单独 (fdcl:ui-on f "*" "cancelclose" ...)。
                case "#oncancelclose":
                    eventName = "cancelclose"; break;
                case "#oninitialize":
                case "#oninit": eventName = "init"; break;
                default: eventName = suffix.TrimStart('#'); break;
            }

            // 窗体级事件没有控件段：c:项目/表单#OnSize 只有一个斜杠。
            // 不能只按事件名判断，因为 Size/Click 等名字控件也会用。
            int headSlash = 0;
            for (int i = 2; i < hash; i++) if (handler[i] == '/') headSlash++;
            if (headSlash <= 1) return RegisterEvent(FormPathOf(handler), "*", eventName, null);

            int slash = handler.LastIndexOf('/');
            if (slash < 0 || slash + 1 >= hash) return null;
            string projectForm = handler.Substring(2, slash - 2);      // 项目/表单
            string key = handler.Substring(slash + 1, hash - slash - 1);
            return RegisterEvent(projectForm, key, eventName, null);
        }

        /// <summary>从 "c:项目/表单/键#OnClicked" 里取出 "项目/表单"。</summary>
        private static string FormPathOf(string handler)
        {
            int hash = handler.IndexOf('#');
            string head = hash > 0 ? handler.Substring(0, hash) : handler;
            int slash = head.LastIndexOf('/');
            if (slash <= 2) return null;
            return head.Substring(2);
        }

        private static readonly Dictionary<string, Dictionary<string, string>> Registry =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>登记「表单 + 控件 + 事件 → LISP 函数」，宿主事件回来时用。</summary>
        public static void Register(string formPath, string key, string eventName, string lispFunc)
        {
            if (string.IsNullOrEmpty(formPath) || string.IsNullOrEmpty(key) || string.IsNullOrEmpty(eventName)) return;
            lock (Registry)
            {
                Dictionary<string, string> map;
                if (!Registry.TryGetValue(formPath, out map))
                {
                    map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    Registry[formPath] = map;
                }
                map[key + "#" + eventName] = lispFunc;
            }
        }

        private static string RegisterEvent(string formPath, string key, string eventName, string fallback)
        {
            lock (Registry)
            {
                Dictionary<string, string> map;
                if (Registry.TryGetValue(formPath, out map))
                {
                    string fn;
                    if (map.TryGetValue(key + "#" + eventName, out fn)) return fn;
                    if (eventName == "click" && map.TryGetValue(key + "#accept", out fn)) return fn;
                    if (eventName == "click" && map.TryGetValue(key + "#cancel", out fn)) return fn;
                }
            }
            return fallback;
        }

        // ---------------- 请求 ----------------

        public static string Request(FdclIpcForm form, string cmd, params string[] args)
        {
            if (form == null || form.Closed || form.ReqWriter == null) return null;
            try
            {
            var line = new StringBuilder(cmd);
            foreach (string arg in args)
            {
                line.Append('\t');
                line.Append(B64(arg));
            }
            // input/message/file 是宿主进程里的模态窗，用户可能停留很久，不能用常规 1.8 秒超时；
            // 给 10 分钟上限，宿主被杀时管道断开仍会立刻返回。
            int timeout = cmd == "loaded" ? 4500
                : (cmd == "stats" ? 3000
                : ((cmd == "input" || cmd == "message" || cmd == "file") ? 600000 : 1800));
            string reply = null;
            bool timedOut = false;
            lock (form.ReqIo)
            {
                if (form.Closed || form.ReqWriter == null || form.ReplyDead) return null;
                lock (form.ReqGate)
                {
                    if (form.ReplyDead) return null;
                    form.ReplyLine = null;
                    form.ReplyError = null;
                    form.ReplyReady = false;
                    form.ReplyClosed = false;
                }
                try
                {
                    form.ReqWriter.WriteLine(line.ToString());
                }
                catch (Exception ex)
                {
                    FdclSession.Log("宿主请求发送失败 " + cmd + "：" + ex.Message);
                    return null;
                }

                // 用时间戳算剩余超时，免去每次请求都 Stopwatch.StartNew() 的小对象分配
                long startTs = Stopwatch.GetTimestamp();
                long freq = Stopwatch.Frequency;
                lock (form.ReqGate)
                {
                    form.ReadWanted = true;      // 写完了，放读线程去 ReadLine
                    Monitor.PulseAll(form.ReqGate);
                    while (!form.ReplyReady)
                    {
                        long elapsedMs = (Stopwatch.GetTimestamp() - startTs) * 1000L / freq;
                        int remain = timeout - (int)elapsedMs;
                        if (remain <= 0) { timedOut = true; break; }
                        Monitor.Wait(form.ReqGate, remain);
                    }
                    if (!timedOut)
                    {
                        if (form.ReplyError != null)
                            FdclSession.Log("宿主回执读取失败 " + cmd + "：" + form.ReplyError.Message);
                        reply = form.ReplyLine;
                    }
                }

                if (timedOut)
                {
                    FdclSession.Log("宿主 " + timeout + "ms 没有回执（" + cmd + "），断开这个宿主");
                    // 先标记关闭，再扔到后台拆管道、杀进程。
                    // 绝不能在 CAD 主线程上 Dispose 一个还有阻塞读挂着的管道：那个读在等宿主回话，
                    // Dispose 会陪着一起等，CAD 就此冻住（这就是用户遇到的「卡死」）。
                    try { form.Closed = true; } catch { }
                    var req = form.Req;
                    form.Req = null;
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try { if (req != null) req.Dispose(); } catch { }
                    });
                    if (form.Warm) { try { ReleaseWarm(true); } catch { } }
                    else
                    {
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            try { if (form.Process != null && !form.Process.HasExited) form.Process.Kill(); } catch { }
                        });
                    }
                    return null;
                }
            }
            if (string.IsNullOrEmpty(reply)) return null;
            string[] parts = reply.Split('\t');
            if (parts[0] != "ok") return null;
            return parts.Length > 1 ? UnB64(parts[1]) : string.Empty;
            }
            catch (Exception ex)
            {
                // 宿主通信任何一步异常都不能外抛到 CAD 调用栈。
                FdclSession.Log("宿主请求异常 " + cmd + "（已拦下）：" + ex.Message);
                return null;
            }
        }

        /// <summary>给一张表单起常驻回执读线程（StartOnce 与自检共用）。</summary>
        internal static void StartReplyPump(FdclIpcForm form, string name)
        {
            var thread = new Thread(delegate () { ReadReplies(form); });
            thread.IsBackground = true;
            thread.Name = name;
            form.ReplyThread = thread;
            thread.Start();
        }

        /// <summary>
        /// 每张表单一个常驻读线程，按需读：只有请求方写完整一行并置 ReadWanted 后才 ReadLine，
        /// 把回执放进 ReplyLine 唤醒等待方；读到 null / 抛异常说明宿主没了，置 ReplyDead
        /// 让之后所有请求立刻拿到 nil。
        /// </summary>
        private static void ReadReplies(FdclIpcForm form)
        {
            StreamReader reader = null;
            try { reader = form.ReqReader; } catch { }
            try
            {
                while (reader != null)
                {
                    lock (form.ReqGate)
                    {
                        while (!form.ReadWanted && !form.StopPump) Monitor.Wait(form.ReqGate);
                        if (form.StopPump) break;
                        form.ReadWanted = false;
                    }
                    string line = reader.ReadLine();
                    lock (form.ReqGate)
                    {
                        form.ReplyLine = line;
                        form.ReplyReady = true;
                        if (line == null) form.ReplyClosed = true;
                        Monitor.PulseAll(form.ReqGate);
                    }
                    if (line == null) break;
                }
            }
            catch (Exception ex)
            {
                lock (form.ReqGate)
                {
                    form.ReplyError = ex;
                    form.ReplyLine = null;
                    form.ReplyReady = true;
                    form.ReplyClosed = true;
                    Monitor.PulseAll(form.ReqGate);
                }
            }
            finally
            {
                lock (form.ReqGate)
                {
                    form.ReplyDead = true;
                    // 唤醒可能还在等回执的请求方（它接下来会看到 ReplyLine == null）
                    form.ReplyReady = true;
                    Monitor.PulseAll(form.ReqGate);
                }
            }
        }

        public static void Close(FdclIpcForm form, string reason)
        {
            if (form == null || form.Closed) return;
            try
            {
                try { Request(form, "close", string.IsNullOrEmpty(reason) ? "close" : reason); }
                catch (Exception ex) { FdclSession.Log("请求关闭宿主异常（已拦下）：" + ex.Message); }

                // 热宿主的进程要留着，只等它把窗关掉
                if (form.Warm)
                {
                    var release = new Thread(delegate ()
                    {
                        try
                        {
                            int waited = 0;
                            while (!form.Closed && waited < 3000) { Thread.Sleep(50); waited += 50; }
                            if (!form.Closed) ReleaseWarm(true);
                        }
                        catch { }
                    });
                    release.IsBackground = true;
                    release.Name = "fdcl-warm-release";
                    try { release.Start(); }
                    catch (Exception ex) { FdclSession.Log("热宿主释放线程启动失败：" + ex.Message); }
                    return;
                }

                // 宿主自己会退出；兜底等一会儿还没走就强制结束
                var timer = new Thread(delegate ()
                {
                    try { if (form.Process != null && !form.Process.WaitForExit(3000)) form.Process.Kill(); }
                    catch { }
                    try { Reap(form); } catch { }
                });
                timer.IsBackground = true;
                try { timer.Start(); }
                catch (Exception ex) { FdclSession.Log("宿主回收线程启动失败：" + ex.Message); }
            }
            catch (Exception ex)
            {
                FdclSession.Log("关闭宿主异常（已拦下）：" + ex.Message);
            }
        }

        public static FdclIpcForm Find(string formPath)
        {
            if (string.IsNullOrEmpty(formPath)) return null;
            lock (Gate)
            {
                for (int i = Live.Count - 1; i >= 0; i--)
                {
                    FdclIpcForm form = Live[i];
                    if (form != null && string.Equals(form.FormPath, formPath, StringComparison.OrdinalIgnoreCase))
                        return form;
                }
            }
            return null;
        }

        public static void CloseAll()
        {
            try
            {
                List<FdclIpcForm> copy;
                lock (Gate) { copy = new List<FdclIpcForm>(Live); Live.Clear(); }
                foreach (FdclIpcForm form in copy)
                {
                    try { Close(form, "shutdown"); } catch { }
                }

                // CAD 卸载/退出：顺手把常驻的热宿主也收掉，不留后台进程。
                // 同样不能死等锁：拿不到就直接摘引用，进程交给后台清理（宿主还有 owner 看门狗兜底）。
                bool locked = Monitor.TryEnter(WarmIo, 300);
                try
                {
                    if (locked)
                    {
                        try { if (_warmWriter != null) _warmWriter.WriteLine("quit"); } catch { }
                    }
                }
                finally
                {
                    if (locked) Monitor.Exit(WarmIo);
                }
                DropWarm();
            }
            catch (Exception ex)
            {
                FdclSession.Log("关闭全部宿主异常（已拦下）：" + ex.Message);
            }
        }

        private static void Reap(FdclIpcForm form)
        {
            lock (Gate) { Live.Remove(form); }
            try { form.Dispose(); } catch { }
        }

        // ---------------- spec.json ----------------

        private static string BuildSpec(FdclIpcForm form, FdclControl dialog,
                                        IList<KeyValuePair<string, string>> keys,
                                        IList<string[]> handlers)
        {
            var sb = new StringBuilder();
            sb.Append('{');
            WritePair(sb, "form", form.FormPath, false);
            WritePair(sb, "project", form.ProjectKey, true);
            WritePair(sb, "name", form.FormName, true);
            WritePair(sb, "format", null, true);
            WritePair(sb, "title", dialog.GetText("Title") ?? dialog.GetText("label"), true);
            WritePair(sb, "theme", dialog.GetText("Theme"), true);
            WritePair(sb, "resizable", dialog.GetText("Resizable"), true);

            sb.Append(",\"keys\":[");
            if (keys != null)
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append('[').Append(Quote(keys[i].Key)).Append(',').Append(Quote(keys[i].Value)).Append(']');
                }
            }
            sb.Append(']');

            sb.Append(",\"on\":[");
            if (handlers != null)
            {
                for (int i = 0; i < handlers.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append('[').Append(Quote(handlers[i][0])).Append(',')
                      .Append(Quote(handlers[i][1])).Append(',')
                      .Append(Quote(handlers[i][2])).Append(']');
                }
            }
            sb.Append(']');

            sb.Append(",\"dialog\":");
            WriteControl(sb, dialog);
            sb.Append('}');
            return sb.ToString();
        }

        private static void WriteControl(StringBuilder sb, FdclControl control)
        {
            if (control == null) { sb.Append("null"); return; }
            sb.Append('{');
            sb.Append("\"t\":").Append(Quote(control.Type.ToString()));
            if (!string.IsNullOrEmpty(control.Key)) sb.Append(",\"k\":").Append(Quote(control.Key));
            if (!string.IsNullOrEmpty(control.Name)) sb.Append(",\"n\":").Append(Quote(control.Name));

            if (control.Properties.Count > 0)
            {
                sb.Append(",\"p\":[");
                for (int i = 0; i < control.Properties.Count; i++)
                {
                    FdclProperty p = control.Properties[i];
                    if (i > 0) sb.Append(',');
                    sb.Append('[').Append(Quote(p.Name)).Append(',');
                    WriteValue(sb, p.Value);
                    sb.Append(']');
                }
                sb.Append(']');
            }

            if (control.Children.Count > 0)
            {
                sb.Append(",\"c\":[");
                for (int i = 0; i < control.Children.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteControl(sb, control.Children[i]);
                }
                sb.Append(']');
            }
            sb.Append('}');
        }

        private static void WriteValue(StringBuilder sb, object value)
        {
            if (value == null) { sb.Append("null"); return; }
            if (value is bool) { sb.Append((bool)value ? "true" : "false"); return; }
            if (value is int || value is long || value is short)
            {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }
            if (value is double || value is float || value is decimal)
            {
                sb.Append(Convert.ToDouble(value, CultureInfo.InvariantCulture)
                          .ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            sb.Append(Quote(Convert.ToString(value, CultureInfo.InvariantCulture)));
        }

        private static void WritePair(StringBuilder sb, string name, string value, bool comma)
        {
            if (comma) sb.Append(',');
            sb.Append(Quote(name)).Append(':').Append(Quote(value));
        }

        private static string Quote(string text)
        {
            if (text == null) return "\"\"";
            var sb = new StringBuilder(text.Length + 8);
            sb.Append('"');
            foreach (char c in text)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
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
    }
}
