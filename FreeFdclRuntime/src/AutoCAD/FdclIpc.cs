using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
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

        public Process Process;
        public NamedPipeClientStream Req;
        public StreamReader ReqReader;
        public StreamWriter ReqWriter;
        public NamedPipeServerStream EvtServer;

        public volatile bool Closed;
        public string CloseReason;
        public int TileCount;

        public readonly Dictionary<string, string> FinalValues =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>宿主播过来的最终值（表单还开着时也会来）。</summary>
        public event Action<string, string> ValueReceived;

        /// <summary>宿主窗口关闭（或进程退出）。</summary>
        public event Action<string> ClosedEvent;

        public bool IsAlive
        {
            get { return !Closed && Process != null && !Process.HasExited; }
        }

        public void RaiseValue(string key, string value)
        {
            FinalValues[key] = value;
            Action<string, string> handler = ValueReceived;
            if (handler != null) handler(key, value);
        }

        public void RaiseClosed(string reason)
        {
            if (Closed) return;
            Closed = true;
            CloseReason = reason;
            Action<string> handler = ClosedEvent;
            if (handler != null) handler(reason);
        }

        public void Dispose()
        {
            try { if (ReqWriter != null) ReqWriter.Dispose(); } catch { }
            try { if (ReqReader != null) ReqReader.Dispose(); } catch { }
            try { if (Req != null) Req.Dispose(); } catch { }
            try { if (EvtServer != null) EvtServer.Dispose(); } catch { }
        }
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

        public static FdclIpcForm Start(FdclIpcForm seed, FdclControl dialog,
                                       IList<KeyValuePair<string, string>> keys,
                                       IList<string[]> handlers,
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

            string dir = Path.Combine(Path.GetTempPath(), "fdcl-ipc");
            Directory.CreateDirectory(dir);
            string specPath = Path.Combine(dir, "form-" + seq + ".json");
            File.WriteAllText(specPath, BuildSpec(seed, dialog, keys, handlers), new UTF8Encoding(false));

            long owner = 0;
            try { owner = AcApp.MainWindow != null ? AcApp.MainWindow.Handle.ToInt64() : 0; } catch { }

            // 事件管道先建好，宿主一起来就能连上
            var evtServer = new NamedPipeServerStream(evtPipe, PipeDirection.In, 1,
                PipeTransmissionMode.Byte, PipeOptions.None);

            var info = new ProcessStartInfo(exe)
            {
                Arguments = "\"" + specPath + "\" " + owner.ToString(CultureInfo.InvariantCulture)
                            + " \"" + reqPipe + "\" \"" + evtPipe + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(exe)
            };

            Process process;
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
            seed.Process = process;
            seed.EvtServer = evtServer;

            // 请求管道：等宿主把窗口建好再连
            var req = new NamedPipeClientStream(".", reqPipe, PipeDirection.InOut, PipeOptions.None);
            seed.Req = req;
            bool connected = false;
            for (int i = 0; i < 40 && !connected; i++)
            {
                try
                {
                    req.Connect(250);
                    connected = true;
                }
                catch (Exception)
                {
                    if (process.HasExited) break;
                }
            }
            if (!connected)
            {
                error = "连接宿主超时（宿主可能已退出）";
                try { process.Kill(); } catch { }
                seed.Dispose();
                return null;
            }

            seed.ReqReader = new StreamReader(req, Encoding.UTF8);
            seed.ReqWriter = new StreamWriter(req, new UTF8Encoding(false)) { AutoFlush = true };
            try { req.ReadTimeout = 6000; } catch { }

            // 事件读取线程
            var evtThread = new Thread(delegate () { ReadEvents(seed); });
            evtThread.IsBackground = true;
            evtThread.Name = "fdcl-evt-" + seq;
            evtThread.Start();

            string stats = Request(seed, "stats");
            int count;
            if (stats != null && int.TryParse(stats.Split('|')[0], out count)) seed.TileCount = count;

            lock (Gate) { Live.Add(seed); }
            HookPump();

            FdclSession.Log("独立界面已启动：" + seed.FormPath + "，控件 " + seed.TileCount
                            + " 个，宿主 pid=" + process.Id);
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
                            case "D":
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
            if (!form.Closed) form.RaiseClosed("host-gone");
            Reap(form);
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
            }
        }

        private static void HookPump()
        {
            if (_pumpHooked) return;
            try
            {
                AcApp.Idle += delegate { Drain(); };
                _pumpHooked = true;
            }
            catch (Exception ex)
            {
                FdclSession.Log("空闲泵挂载失败（仍可用 fdcl:ui-pump 手动泵）：" + ex.Message);
            }
        }

        /// <summary>把宿主推来的事件转成 LISP 回调；只在 CAD 主线程跑。</summary>
        public static int Drain()
        {
            var batch = new List<string[]>();
            lock (PendingGate)
            {
                while (Pending.Count > 0) batch.Add(Pending.Dequeue());
            }
            foreach (string[] item in batch)
            {
                try { FdclSession.DispatchEvent(TranslateHandler(item[0]), item[2], item[1]); }
                catch (Exception ex) { FdclSession.Log("事件派发失败 " + item[0] + "：" + ex.Message); }
            }
            return batch.Count;
        }

        /// <summary>
        /// 宿主里构建器用的是 "c:项目/表单/键#OnClicked" 这种 ODCL 命名，
        /// CAD 这边只认用户 fdcl:ui-on 注册的函数名，所以把事件名换成注册用的短名。
        /// </summary>
        private static string TranslateHandler(string handler)
        {
            if (!handler.StartsWith("c:", StringComparison.OrdinalIgnoreCase)) return handler;
            int hash = handler.IndexOf('#');
            if (hash < 0) return handler;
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
                default: eventName = suffix.TrimStart('#'); break;
            }

            int slash = handler.LastIndexOf('/');
            if (slash < 0 || slash + 1 >= hash) return handler;
            string projectForm = handler.Substring(2, slash - 2);      // 项目/表单
            string key = handler.Substring(slash + 1, hash - slash - 1);
            return RegisterEvent(projectForm, key, eventName, handler);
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
            var line = new StringBuilder(cmd);
            foreach (string arg in args)
            {
                line.Append('\t');
                line.Append(B64(arg));
            }
            try
            {
                form.ReqWriter.WriteLine(line.ToString());
                string reply = form.ReqReader.ReadLine();
                if (string.IsNullOrEmpty(reply)) return null;
                string[] parts = reply.Split('\t');
                if (parts[0] != "ok") return null;
                return parts.Length > 1 ? UnB64(parts[1]) : string.Empty;
            }
            catch (Exception ex)
            {
                FdclSession.Log("宿主请求失败 " + cmd + "：" + ex.Message);
                return null;
            }
        }

        public static void Close(FdclIpcForm form, string reason)
        {
            if (form == null) return;
            Request(form, "close", string.IsNullOrEmpty(reason) ? "close" : reason);
            // 宿主自己会退出；兜底等一会儿还没走就强制结束
            var timer = new Thread(delegate ()
            {
                try
                {
                    if (form.Process != null && !form.Process.WaitForExit(3000)) form.Process.Kill();
                }
                catch { }
                Reap(form);
            });
            timer.IsBackground = true;
            timer.Start();
        }

        public static void CloseAll()
        {
            List<FdclIpcForm> copy;
            lock (Gate) { copy = new List<FdclIpcForm>(Live); Live.Clear(); }
            foreach (FdclIpcForm form in copy)
            {
                try { Close(form, "shutdown"); } catch { }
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
