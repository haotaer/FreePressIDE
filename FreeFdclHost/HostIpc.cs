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

        public static FreePressIde.Fdcl.AutoCAD.FdclFormHost Form;

        public static void Attach(Dispatcher dispatcher) { _dispatcher = dispatcher; }

        // ---------------- 事件推送 ----------------

        public static void ConnectEvents(string pipeName, int timeoutMs)
        {
            var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.None);
            client.Connect(timeoutMs);
            _evt = client;
        }

        public static void SendEvent(string handler, string formPath, string closeReason)
        {
            Write("E\t" + B64(handler) + "\t" + B64(closeReason) + "\t" + B64(formPath));
        }

        public static void SendValue(string key, string value)
        {
            Write("V\t" + B64(key) + "\t" + B64(value));
        }

        public static void SendClosed(string reason)
        {
            Write("D\t" + B64(reason));
        }

        private static void Write(string line)
        {
            lock (EvtGate)
            {
                if (_evt == null) return;
                try
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
                    _evt.Write(bytes, 0, bytes.Length);
                    _evt.Flush();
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
                    if (parts.Length < 3) return "err\targs";
                    string key = UnB64(parts[1]);
                    string joined = UnB64(parts[2]);
                    int index = parts.Length > 3 ? ParseInt(UnB64(parts[3]), -1) : -1;
                    FrameworkElement el = form.Tile(key);
                    if (el == null) return "err\tno-tile";
                    string[] items = string.IsNullOrEmpty(joined) ? new string[0] : joined.Split('|');
                    var combo = el as ComboBox;
                    if (combo != null)
                    {
                        combo.Items.Clear();
                        foreach (string it in items) combo.Items.Add(it);
                        if (index >= 0 && index < combo.Items.Count) combo.SelectedIndex = index;
                        form.SyncValue(key);
                        return "ok\t1";
                    }
                    var list = el as ListBox;
                    if (list != null)
                    {
                        list.Items.Clear();
                        foreach (string it in items) list.Items.Add(it);
                        if (index >= 0 && index < list.Items.Count) list.SelectedIndex = index;
                        form.SyncValue(key);
                        return "ok\t1";
                    }
                    return "err\ttype";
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
                    if (form.Window != null) form.Window.Activate();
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
