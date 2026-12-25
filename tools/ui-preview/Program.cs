using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace UiPreview
{
    /// <summary>
    /// 不看 CAD 也能验：用同一条 FdclUiBuilder 渲染路径把动态表单画出来存 PNG。
    /// 全部通过反射调用（运行时的类型是 internal，且依赖 CAD 程序集）。
    /// </summary>
    internal static class Program
    {
        private static Assembly _asm;

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string path);

        private static string FindAcadDir()
        {
            // 本机可能装了多个版本、且不一定在 C: 盘（如 AutoCAD 2024 与 2025 并存），
            // 优先挑与测试目录里已复制的那份 accoremgd.dll 版本（长度相同）匹配的安装目录，
            // 否则取版本号最大的那个。
            long baseLen = 0;
            try
            {
                string baseDll = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "accoremgd.dll");
                if (File.Exists(baseDll)) baseLen = new FileInfo(baseDll).Length;
            }
            catch { }
            string fallback = @"C:\Program Files\Autodesk\AutoCAD 2024";
            foreach (string drive in new[] { "C", "D", "E" })
            {
                string autodesk = drive + @":\Program Files\Autodesk";
                if (!Directory.Exists(autodesk)) continue;
                string[] dirs;
                try { dirs = Directory.GetDirectories(autodesk, "AutoCAD *"); }
                catch { continue; }
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                for (int i = dirs.Length - 1; i >= 0; i--)
                {
                    string core = Path.Combine(dirs[i], "accoremgd.dll");
                    if (!File.Exists(core)) continue;
                    if (baseLen == 0 || new FileInfo(core).Length == baseLen) return dirs[i];
                    if (fallback == @"C:\Program Files\Autodesk\AutoCAD 2024") fallback = dirs[i];
                }
            }
            return fallback;
        }

        [STAThread]
        private static void Main(string[] args)
        {
            // AutoCAD 托管程序集会连带加载其原生依赖，先把安装目录挂进 DLL 搜索路径
            SetDllDirectory(FindAcadDir());

            if (args.Length > 0 && args[0] == "odclform")
            {
                _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
                Type loader = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclProjectLoader", true);
                string file = args[1];
                string outPng = args.Length > 2 ? args[2] : Path.Combine(Path.GetTempPath(), "odcl_form.png");
                MethodInfo load = null;
                foreach (MethodInfo m in loader.GetMethods(BindingFlags.Public | BindingFlags.Static))
                {
                    if (m.Name == "Load" || m.Name == "LoadProject") { load = m; break; }
                }
                object[] lp = new object[load.GetParameters().Length];
                lp[0] = file;
                for (int i = 1; i < lp.Length; i++) lp[i] = load.GetParameters()[i].ParameterType.IsValueType ? Activator.CreateInstance(load.GetParameters()[i].ParameterType) : null;
                object info = load.Invoke(null, lp);
                Console.WriteLine("load -> " + (info == null ? "null" : "ok"));
                if (info == null) return;
                object doc = info.GetType().GetProperty("Doc")?.GetValue(info) ?? info.GetType().GetField("Doc")?.GetValue(info);
                var warnings = (System.Collections.IEnumerable)info.GetType().GetProperty("Warnings")?.GetValue(info);
                if (warnings != null) foreach (object w in warnings) Console.WriteLine("  warn: " + w);
                if (doc == null) { Console.WriteLine("  doc null"); return; }
                var dialogs = (System.Collections.IList)doc.GetType().GetField("Dialogs").GetValue(doc);
                Console.WriteLine("  dialogs=" + dialogs.Count);
                if (dialogs.Count == 0) return;
                object dlg0 = dialogs[0];
                Type hostT0 = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclFormHost", true);
                MethodInfo show0 = hostT0.GetMethod("Show", BindingFlags.Public | BindingFlags.Static);
                object[] sp = { info, dlg0, null };
                object host0 = show0.Invoke(null, sp);
                Console.WriteLine("  show -> " + (host0 == null ? "null " + sp[2] : "ok"));
                if (host0 == null) return;
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                object winObj = hostT0.GetField("Window", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(host0);
                var win = winObj as System.Windows.Window;
                if (win == null) { Console.WriteLine("  window null"); return; }
                win.Measure(new System.Windows.Size(win.Width, win.Height));
                win.Arrange(new System.Windows.Rect(0, 0, win.Width, win.Height));
                win.UpdateLayout();
                var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)win.Width, (int)win.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                bmp.Render(win);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using (var fs = File.Create(outPng)) enc.Save(fs);
                Console.WriteLine("  saved " + outPng + " " + (int)win.Width + "x" + (int)win.Height);
                return;
            }

            if (args.Length > 0 && args[0] == "events")
            {
                // events <dir|file>：统计 odcl 里真实写到文件中的事件属性（PropEvent），按控件类型汇总
                try
                {
                    _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
                    Type reader = _asm.GetType("FreePressIde.Fdcl.AutoCAD.OdclArchiveReader", true);
                    var tryRead = reader.GetMethod("TryRead", BindingFlags.Public | BindingFlags.Static);
                    string dir = args.Length > 1 ? args[1] : @"D:\FreePress\ODCL";
                    string[] files = File.Exists(dir) ? new[] { dir } : Directory.GetFiles(dir, "*.odcl");
                    var eventIds = new[] { 11, 12, 13, 14, 15, 16, 90, 104, 141, 188, 118, 119, 156, 172, 173, 174, 175, 176, 177 };
                    var counts = new System.Collections.Generic.Dictionary<string, int>();
                    var typeNames = new System.Collections.Generic.Dictionary<int, string>();
                    foreach (string file in files)
                    {
                        object[] p = { file, null, null };
                        if (!(bool)tryRead.Invoke(null, p) || p[1] == null) continue;
                        object project = p[1];
                        var forms = (System.Collections.IList)project.GetType().GetField("Forms").GetValue(project);
                        foreach (object form in forms)
                        {
                            var stack = new System.Collections.Generic.Stack<object>();
                            stack.Push(form);
                            var childrenAll = (System.Collections.IList)form.GetType().GetField("Children").GetValue(form);
                            foreach (object c in childrenAll) stack.Push(c);
                            while (stack.Count > 0)
                            {
                                object node = stack.Pop();
                                int typeId = Convert.ToInt32(Field(node, "TypeId"));
                                var props = (System.Collections.IDictionary)node.GetType().GetField("Props").GetValue(node);
                                foreach (int id in eventIds)
                                {
                                    if (!props.Contains(id) || props[id] == null) continue;
                                    string val = Convert.ToString(props[id]);
                                    if (string.IsNullOrEmpty(val) || val.IndexOf("#On", StringComparison.Ordinal) < 0) continue;
                                    string handler = val;
                                    int hash = val.LastIndexOf('#');
                                    if (hash >= 0) handler = val.Substring(hash + 1);
                                    string key = "type" + typeId + " " + TypeLabel(typeId) + " -> " + handler;
                                    counts[key] = (counts.TryGetValue(key, out int n) ? n : 0) + 1;
                                }
                            }
                        }
                    }
                    var ordered = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, int>>(counts);
                    ordered.Sort(delegate (System.Collections.Generic.KeyValuePair<string, int> x, System.Collections.Generic.KeyValuePair<string, int> y) { return y.Value.CompareTo(x.Value); });
                    foreach (var kv in ordered)
                        Console.WriteLine(kv.Value.ToString().PadLeft(4) + "  " + kv.Key);
                    Console.WriteLine("总计 " + counts.Count + " 种 控件类型×事件 组合");
                }
                catch (Exception ex)
                {
                    Console.WriteLine("events failed: " + ex.GetType().Name + " " + ex.Message);
                }
                return;
            }

            if (args.Length > 0 && args[0] == "projectio")
            {
                // projectio <odcl>：验证 解包→重新封容器→再解析，以及 base64 导出/导入
                try
                {
                    _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
                    Type bin = _asm.GetType("FreePressIde.Fdcl.AutoCAD.OdclBinary", true);
                    Type reader = _asm.GetType("FreePressIde.Fdcl.AutoCAD.OdclArchiveReader", true);
                    Type loaderT = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclProjectLoader", true);

                    string file = args[1];
                    byte[] all = File.ReadAllBytes(file);
                    object[] dp = { all, null, null };
                    bool okDec = (bool)bin.GetMethod("TryDecodePayload").Invoke(null, dp);
                    byte[] payload = dp[1] as byte[];
                    Console.WriteLine("decode=" + okDec + " la=" + dp[2] + " payload=" + (payload == null ? 0 : payload.Length));

                    object[] ep = { payload, null, null };
                    bool okEnc = (bool)bin.GetMethod("TryEncodeContainer").Invoke(null, ep);
                    byte[] container = ep[1] as byte[];
                    Console.WriteLine("encode=" + okEnc + " " + ep[2] + " size=" + (container == null ? 0 : container.Length));
                    if (container != null)
                    {
                        string tmp = Path.Combine(Path.GetTempPath(), "fdcl_roundtrip.odcl");
                        File.WriteAllBytes(tmp, container);
                        object[] rp = { tmp, null, null };
                        bool okR = (bool)reader.GetMethod("TryRead").Invoke(null, rp);
                        object proj = rp[1];
                        int forms = proj == null ? 0 : ((System.Collections.IList)proj.GetType().GetField("Forms").GetValue(proj)).Count;
                        Console.WriteLine("re-read=" + okR + " " + rp[2] + " forms=" + forms + " -> " + tmp);
                    }

                    // base64 导出 → LoadFromBytes 再导入
                    string b64 = Convert.ToBase64String(payload);
                    Console.WriteLine("base64 len=" + b64.Length);
                    byte[] back = Convert.FromBase64String(b64);
                    MethodInfo lfb = loaderT.GetMethod("LoadFromBytes", BindingFlags.Public | BindingFlags.Static);
                    object[] ia = { back, "RT", "import-base64", null };
                    object info = lfb.Invoke(null, ia);
                    if (info == null) Console.WriteLine("import FAILED: " + ia[3]);
                    else
                    {
                        object doc = info.GetType().GetField("Doc").GetValue(info);
                        var dialogs = (System.Collections.IList)doc.GetType().GetField("Dialogs").GetValue(doc);
                        object pics = info.GetType().GetField("Pictures").GetValue(info);
                        Console.WriteLine("import ok key=" + info.GetType().GetField("Key").GetValue(info)
                            + " dialogs=" + dialogs.Count
                            + " pictures=" + ((System.Collections.IDictionary)pics).Count);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("projectio failed: " + ex.GetType().Name + " " + ex.Message);
                }
                return;
            }

            if (args.Length > 0 && args[0] == "iconshot")
            {
                // iconshot <iconFile> <outPng> [title]
                try
                {
                    _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
                    Type hostT = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclFormHost", true);
                    MethodInfo setIcon = hostT.GetMethod("SetWindowIcon", BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public);
                    var win = new System.Windows.Window
                    {
                        Title = args.Length > 3 ? args[3] : "FDCL 图标测试",
                        Width = 420,
                        Height = 220,
                        WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
                        Left = 120,
                        Top = 120,
                        Content = new System.Windows.Controls.TextBlock
                        {
                            Text = "标题栏图标：" + Path.GetFileName(args[1]),
                            Margin = new System.Windows.Thickness(16),
                            FontSize = 14
                        }
                    };
                    object ok = setIcon.Invoke(null, new object[] { win, args[1] });
                    Console.WriteLine("SetWindowIcon=" + ok + " icon=" + (win.Icon == null ? "null" : win.Icon.Width + "x" + win.Icon.Height));
                    win.Show();
                    win.Activate();
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    System.Threading.Thread.Sleep(700);
                    IntPtr hwndI = new System.Windows.Interop.WindowInteropHelper(win).Handle;
                    RECT rectI;
                    GetWindowRect(hwndI, out rectI);
                    int wi = rectI.Right - rectI.Left, hi = rectI.Bottom - rectI.Top;
                    string outI = args.Length > 2 ? args[2] : Path.Combine(Path.GetTempPath(), "fdcl_icon_window.png");
                    using (var bmpI = new System.Drawing.Bitmap(wi, hi))
                    {
                        using (var gI = System.Drawing.Graphics.FromImage(bmpI))
                            gI.CopyFromScreen(rectI.Left, rectI.Top, 0, 0, new System.Drawing.Size(wi, hi));
                        bmpI.Save(outI, System.Drawing.Imaging.ImageFormat.Png);
                        Console.WriteLine("saved " + outI + " " + wi + "x" + hi + " at " + rectI.Left + "," + rectI.Top);
                    }
                    win.Close();
                }
                catch (Exception ex)
                {
                    Console.WriteLine("iconshot failed: " + ex.GetType().Name + " " + ex.Message);
                }
                return;
            }

            if (args.Length > 0 && args[0] == "keytest")
            {
                // keytest <odcl> <tileKey> <spec1,spec2,...>  —— 真实注入按键，统计目标按钮被点了几次
                try
                {
                    _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
                    Type loaderK = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclProjectLoader", true);
                    MethodInfo loadK = null;
                    foreach (MethodInfo m in loaderK.GetMethods(BindingFlags.Public | BindingFlags.Static))
                        if (m.Name == "Load" || m.Name == "LoadProject") { loadK = m; break; }
                    object[] lpK = new object[loadK.GetParameters().Length];
                    lpK[0] = args[1];
                    for (int i = 1; i < lpK.Length; i++)
                        lpK[i] = loadK.GetParameters()[i].ParameterType.IsValueType
                            ? Activator.CreateInstance(loadK.GetParameters()[i].ParameterType) : null;
                    object infoK = loadK.Invoke(null, lpK);
                    object docK = infoK.GetType().GetProperty("Doc")?.GetValue(infoK) ?? infoK.GetType().GetField("Doc")?.GetValue(infoK);
                    var dialogsK = (System.Collections.IList)docK.GetType().GetField("Dialogs").GetValue(docK);
                    Type hostTK = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclFormHost", true);
                    MethodInfo showK = hostTK.GetMethod("Show", BindingFlags.Public | BindingFlags.Static);

                    // 表单属性路径：必须在 Show 之前写入（Show 内部 HookShortcuts 读属性）
                    string propShortcuts = args.Length > 4 ? args[4] : null;
                    if (!string.IsNullOrEmpty(propShortcuts))
                    {
                        object dlgPre = dialogsK[0];
                        dlgPre.GetType().GetMethod("Set", new[] { typeof(string), typeof(object), typeof(string) })
                               .Invoke(dlgPre, new object[] { "shortcuts", propShortcuts, "常用" });
                        Console.WriteLine("prop shortcuts = " + propShortcuts);
                    }

                    object[] spK = { infoK, dialogsK[0], null };
                    object hostK = showK.Invoke(null, spK);
                    if (hostK == null) { Console.WriteLine("show null: " + spK[2]); return; }
                    var winK = hostTK.GetField("Window", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                                     .GetValue(hostK) as System.Windows.Window;

                    string tileK = args[2];
                    object tileObj = hostTK.GetMethod("Tile", BindingFlags.Public | BindingFlags.Instance)
                                           .Invoke(hostK, new object[] { tileK });
                    var targetBtn = tileObj as System.Windows.Controls.Primitives.ButtonBase;
                    if (targetBtn == null) { Console.WriteLine("tile " + tileK + " 不是按钮"); return; }

                    int clicks = 0;
                    targetBtn.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent,
                        new System.Windows.RoutedEventHandler(delegate { clicks++; }));

                    string[] specs = args[3].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                    MethodInfo bindKey = hostTK.GetMethod("BindKey", BindingFlags.Public | BindingFlags.Instance);
                    if (string.IsNullOrEmpty(propShortcuts))
                    {
                        foreach (string specRaw in specs)
                        {
                            string spec = specRaw.Trim();
                            object[] bargs = { spec, tileK, null };
                            bool okK = (bool)bindKey.Invoke(hostK, bargs);
                            Console.WriteLine("bind " + spec + " -> " + tileK + " = " + okK + (okK ? "" : " " + bargs[2]));
                        }
                    }
                    else
                    {
                        object kb = hostTK.GetField("KeyBindings", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).GetValue(hostK);
                        Console.WriteLine("KeyBindings.Count(来自表单属性) = " + kb.GetType().GetProperty("Count").GetValue(kb));
                    }
                    Console.WriteLine("keys = " + string.Join(" | ",
                        (string[])hostTK.GetMethod("DescribeKeys", BindingFlags.Public | BindingFlags.Instance)
                                        .Invoke(hostK, new object[0])));

                    winK.Show();
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    IntPtr hwndK = new System.Windows.Interop.WindowInteropHelper(winK).Handle;
                    SetForegroundWindow(hwndK);
                    System.Threading.Thread.Sleep(400);

                    Pump(winK);
                    if (GetForegroundWindow() != hwndK)
                    {
                        SetForegroundWindow(hwndK);
                        System.Threading.Thread.Sleep(300);
                        Pump(winK);
                    }
                    bool active = GetForegroundWindow() == hwndK;
                    Console.WriteLine("foreground=" + active + (active ? "" : "（未抢到前台，跳过注入以免影响其它窗口）"));
                    RECT rectK; GetWindowRect(hwndK, out rectK);
                    System.Windows.Point pcK = targetBtn.PointToScreen(
                        new System.Windows.Point(targetBtn.ActualWidth / 2, targetBtn.ActualHeight / 2));
                    var srcK = System.Windows.PresentationSource.FromVisual(winK);
                    double scX = 1, scY = 1;
                    if (srcK != null) { scX = srcK.CompositionTarget.TransformToDevice.M11; scY = srcK.CompositionTarget.TransformToDevice.M22; }
                    int cxK = (int)(pcK.X * scX), cyK = (int)(pcK.Y * scY);
                    Console.WriteLine("buttonCenter=" + cxK + "," + cyK + " scale=" + scX + "x" + scY);
                    SetCursorPos(cxK - 8, cyK - 8);
                    System.Threading.Thread.Sleep(120);
                    Pump(winK);
                    SetCursorPos(cxK, cyK);
                    System.Threading.Thread.Sleep(150);
                    Pump(winK);
                    Console.WriteLine("cursor=" + cxK + "," + cyK + " over=" + (System.Windows.Input.Mouse.DirectlyOver == null ? "null" : System.Windows.Input.Mouse.DirectlyOver.GetType().Name));

                    if (!active) { Console.WriteLine("clicks(" + tileK + ") = " + clicks + " (skipped)"); winK.Close(); return; }

                    if (Has(specs, "f5")) { int c0 = clicks; Console.WriteLine("inject F5 …"); SendKey(0x74); Pump(winK); Console.WriteLine("   after f5: clicks+" + (clicks - c0) + " visible=" + winK.IsVisible + " alive=" + IsAlive(hostK)); }
                    if (Has(specs, "mmb") || Has(specs, "中键"))
                    {
                        Console.WriteLine("inject MiddleClick …");
                        int c1 = clicks;
                        SetCursorPos(cxK - 6, cyK - 6); System.Threading.Thread.Sleep(80); Pump(winK);
                        SetCursorPos(cxK, cyK); System.Threading.Thread.Sleep(120); Pump(winK);
                        SendMouse(MOUSEEVENTF_MIDDLEDOWN); System.Threading.Thread.Sleep(60); SendMouse(MOUSEEVENTF_MIDDLEUP);
                        Pump(winK);
                        Console.WriteLine("   after mmb: clicks+" + (clicks - c1) + " visible=" + winK.IsVisible + " alive=" + IsAlive(hostK));
                    }
                    if (Has(specs, "ctrl+shift+z"))
                    {
                        Console.WriteLine("inject Ctrl+Shift+Z …");
                        int c2 = clicks;
                        SendKeyDown(0x11); SendKeyDown(0x10); SendKey(0x5A);
                        SendKeyUp(0x10); SendKeyUp(0x11);
                        Pump(winK);
                        Console.WriteLine("   after ctrl+shift+z: clicks+" + (clicks - c2) + " visible=" + winK.IsVisible + " alive=" + IsAlive(hostK));
                    }
                    if (Has(specs, "escape") || Has(specs, "esc"))
                    {
                        Console.WriteLine("inject Escape …");
                        int c3 = clicks; SendKey(0x1B); Pump(winK);
                        Console.WriteLine("   after escape: clicks+" + (clicks - c3) + " visible=" + winK.IsVisible + " alive=" + IsAlive(hostK));
                    }

                    if (Has(specs, "dblclick"))
                    {
                        int c4 = clicks; Console.WriteLine("inject LeftDoubleClick …");
                        SendMouse(MOUSEEVENTF_LEFTDOWN); System.Threading.Thread.Sleep(30); SendMouse(MOUSEEVENTF_LEFTUP);
                        System.Threading.Thread.Sleep(60);
                        SendMouse(MOUSEEVENTF_LEFTDOWN); System.Threading.Thread.Sleep(30); SendMouse(MOUSEEVENTF_LEFTUP);
                        Pump(winK);
                        Console.WriteLine("   after dblclick: clicks+" + (clicks - c4) + " visible=" + winK.IsVisible);
                    }
                    if (Has(specs, "wheelup") || Has(specs, "wheeldown"))
                    {
                        int c5 = clicks; Console.WriteLine("inject WheelUp …");
                        SendWheel(Has(specs, "wheeldown") ? -120 : 120);
                        Pump(winK);
                        Console.WriteLine("   after wheel: clicks+" + (clicks - c5) + " visible=" + winK.IsVisible);
                    }

                    System.Threading.Thread.Sleep(300);
                    Pump(winK);
                    Console.WriteLine("clicks(" + tileK + ") = " + clicks);
                    winK.Close();
                }
                catch (Exception ex)
                {
                    Console.WriteLine("keytest failed: " + ex.GetType().Name + " " + ex.Message);
                }
                return;
            }
            if (args.Length > 0 && args[0] == "shot")
            {
                try
                {
                    _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
                    Type loader3 = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclProjectLoader", true);
                    MethodInfo load3 = null;
                    foreach (MethodInfo m in loader3.GetMethods(BindingFlags.Public | BindingFlags.Static))
                    {
                        if (m.Name == "Load" || m.Name == "LoadProject") { load3 = m; break; }
                    }
                    object[] lp3 = new object[load3.GetParameters().Length];
                    lp3[0] = args[1];
                    for (int i = 1; i < lp3.Length; i++) lp3[i] = load3.GetParameters()[i].ParameterType.IsValueType ? Activator.CreateInstance(load3.GetParameters()[i].ParameterType) : null;
                    object info3 = load3.Invoke(null, lp3);
                    object doc3 = info3.GetType().GetProperty("Doc")?.GetValue(info3) ?? info3.GetType().GetField("Doc")?.GetValue(info3);
                    var dialogs3 = (System.Collections.IList)doc3.GetType().GetField("Dialogs").GetValue(doc3);
                    Type hostT3 = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclFormHost", true);
                    MethodInfo show3 = hostT3.GetMethod("Show", BindingFlags.Public | BindingFlags.Static);
                    object[] sp3 = { info3, dialogs3[0], null };
                    object host3 = show3.Invoke(null, sp3);
                    if (host3 == null) { Console.WriteLine("show null: " + sp3[2]); return; }
                    var win3 = hostT3.GetField("Window", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).GetValue(host3) as System.Windows.Window;
                    if (win3 == null) { Console.WriteLine("window null"); return; }
                    win3.Show();
                    win3.Activate();
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    System.Threading.Thread.Sleep(700);
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    IntPtr hwnd3 = new System.Windows.Interop.WindowInteropHelper(win3).Handle;
                    RECT rect;
                    GetWindowRect(hwnd3, out rect);
                    int w3 = rect.Right - rect.Left, h3 = rect.Bottom - rect.Top;
                    using (var bmp3 = new System.Drawing.Bitmap(w3, h3))
                    {
                        using (var g = System.Drawing.Graphics.FromImage(bmp3))
                            g.CopyFromScreen(rect.Left, rect.Top, 0, 0, new System.Drawing.Size(w3, h3));
                        string outPng3 = args.Length > 2 ? args[2] : Path.Combine(Path.GetTempPath(), "odcl_window.png");
                        bmp3.Save(outPng3, System.Drawing.Imaging.ImageFormat.Png);
                        Console.WriteLine("saved " + outPng3 + " " + w3 + "x" + h3 + " at " + rect.Left + "," + rect.Top);
                    }
                    win3.Close();
                }
                catch (Exception ex)
                {
                    Console.WriteLine("shot failed: " + ex.GetType().Name + " " + ex.Message);
                }
                return;
            }

            if (args.Length > 0 && args[0] == "tree")
            {
                try
                {
                    _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
                    Type loader2 = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclProjectLoader", true);
                    MethodInfo load2 = null;
                    foreach (MethodInfo m in loader2.GetMethods(BindingFlags.Public | BindingFlags.Static))
                    {
                        if (m.Name == "Load" || m.Name == "LoadProject") { load2 = m; break; }
                    }
                    object[] lp2 = new object[load2.GetParameters().Length];
                    lp2[0] = args[1];
                    for (int i = 1; i < lp2.Length; i++) lp2[i] = load2.GetParameters()[i].ParameterType.IsValueType ? Activator.CreateInstance(load2.GetParameters()[i].ParameterType) : null;
                    object info2 = load2.Invoke(null, lp2);
                    object doc2 = info2 == null ? null : (info2.GetType().GetProperty("Doc")?.GetValue(info2) ?? info2.GetType().GetField("Doc")?.GetValue(info2));
                    if (doc2 == null) { Console.WriteLine("doc null: " + (info2 == null ? "info null" : "no Doc")); return; }
                    var dialogs2 = (System.Collections.IList)doc2.GetType().GetField("Dialogs").GetValue(doc2);
                    Type hostT2 = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclFormHost", true);
                    MethodInfo show2 = hostT2.GetMethod("Show", BindingFlags.Public | BindingFlags.Static);
                    object[] sp2 = { info2, dialogs2[0], null };
                    object host2 = show2.Invoke(null, sp2);
                    if (host2 == null) { Console.WriteLine("show null: " + sp2[2]); return; }
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    var win2 = hostT2.GetField("Window", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(host2) as System.Windows.Window;
                    if (win2 == null) { Console.WriteLine("window null"); return; }
                    win2.Measure(new System.Windows.Size(win2.Width, win2.Height));
                    win2.Arrange(new System.Windows.Rect(0, 0, win2.Width, win2.Height));
                    win2.UpdateLayout();
                    int budget = args.Length > 2 ? int.Parse(args[2]) : 400;
                    DumpTree(win2, 0, ref budget);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("tree failed: " + ex.GetType().Name + " " + ex.Message);
                }
                return;
            }

            if (args.Length > 0 && args[0] == "odcldump")
            {
                _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
                Type reader = _asm.GetType("FreePressIde.Fdcl.AutoCAD.OdclArchiveReader", true);
                var tryRead = reader.GetMethod("TryRead", BindingFlags.Public | BindingFlags.Static);
                string dir = args.Length > 1 ? args[1] : @"D:\FreePress\ODCL";
                string[] files = File.Exists(dir) ? new[] { dir } : Directory.GetFiles(dir, "*.odcl");
                foreach (string file in files)
                {
                    object[] p = { file, null, null };
                    bool ok = (bool)tryRead.Invoke(null, p);
                    Console.WriteLine("== " + Path.GetFileName(file) + " -> " + ok + " " + p[2]);
                    var trace = (System.Collections.IList)reader.GetField("Trace", BindingFlags.Public | BindingFlags.Static).GetValue(null);
                    int limit = args.Length > 2 ? int.Parse(args[2]) : 0;
                    for (int i = 0; i < trace.Count && i < limit; i++) Console.WriteLine("    #" + i + " " + trace[i]);
                    object project = p[1];
                    if (project == null) continue;
                    // 图片表（属性 135 TitleBarIcon 引用的就是这里的 ID）
                    object picsObj = project.GetType().GetField("Pictures").GetValue(project);
                    var pics = (System.Collections.IDictionary)picsObj;
                    Console.WriteLine("  pictures=" + pics.Count + " declared=" + Field(project, "PictureCount"));
                    foreach (System.Collections.DictionaryEntry e in pics)
                    {
                        object pic = e.Value;
                        Console.WriteLine("    pic id=" + e.Key + " type=" + Field(pic, "Type")
                            + " " + Field(pic, "Width") + "x" + Field(pic, "Height")
                            + " png=" + (Field(pic, "Png") == null ? "-" : ((byte[])Field(pic, "Png")).Length + "B")
                            + (Field(pic, "Error") == null ? "" : " err=" + Field(pic, "Error")));
                    }
                    var warns = (System.Collections.IList)project.GetType().GetField("PictureWarnings").GetValue(project);
                    foreach (object w in warns) Console.WriteLine("    pic-warn " + w);
                    var formList = (System.Collections.IList)project.GetType().GetField("Forms").GetValue(project);
                    foreach (object form in formList)
                    {
                        Console.WriteLine("  form " + Field(form, "Name") + " type=" + Field(form, "TypeId")
                            + " " + Field(form, "Left") + "," + Field(form, "Top") + " " + Field(form, "Width") + "x" + Field(form, "Height")
                            + " title=" + Field(form, "Title") + " iconId=" + Field(form, "IconId"));
                        object propsObj = form.GetType().GetField("Props").GetValue(form);
                        if (propsObj is System.Collections.IDictionary props && props.Contains(135))
                            Console.WriteLine("      prop135=" + props[135]);
                        var children = (System.Collections.IList)form.GetType().GetField("Children").GetValue(form);
                        foreach (object c in children)
                        {
                            Console.WriteLine("    ctl " + Field(c, "Name") + " type=" + Field(c, "TypeId")
                                + " " + Field(c, "Left") + "," + Field(c, "Top") + " " + Field(c, "Width") + "x" + Field(c, "Height")
                                + " text=" + Field(c, "Text") + " title=" + Field(c, "Title")
                                + (("" + Field(c, "HasBackColor")) == "True" ? " bg=" + Hex32(Field(c, "BackColor")) : "")
                                + (("" + Field(c, "HasForeColor")) == "True" ? " fg=" + Hex32(Field(c, "ForeColor")) : ""));
                        }
                    }
                }
                return;
            }

            if (args.Length > 0 && args[0] == "odclraw")
            {
                _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
                Type odcl = _asm.GetType("FreePressIde.Fdcl.AutoCAD.OdclBinary", true);
                var decode = odcl.GetMethod("TryDecodePayload", BindingFlags.Public | BindingFlags.Static);
                string file = args[1];
                object[] p = { File.ReadAllBytes(file), null, null };
                bool ok = (bool)decode.Invoke(null, p);
                Console.WriteLine("decode=" + ok + " why=" + p[2]);
                byte[] data = p[1] as byte[];
                if (data == null) return;
                Console.WriteLine("payload=" + data.Length + " bytes");
                int printable = 0;
                foreach (byte b in data) if (b >= 32 && b < 127) printable++;
                Console.WriteLine("printable ratio=" + (data.Length == 0 ? 0 : printable * 100.0 / data.Length).ToString("F1") + "%");
                int n = Math.Min(data.Length, 512);
                var hex = new System.Text.StringBuilder();
                for (int i = 0; i < n; i++) hex.Append(data[i].ToString("X2")).Append(i % 32 == 31 ? "\n" : " ");
                Console.WriteLine(hex.ToString());
                Console.WriteLine("---- ascii ----");
                var txt = new System.Text.StringBuilder();
                for (int i = 0; i < n; i++) txt.Append(data[i] >= 32 && data[i] < 127 ? (char)data[i] : '.');
                Console.WriteLine(txt.ToString());
                return;
            }

            if (args.Length > 0 && args[0] == "odcl")
            {
                _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
                Type odcl = _asm.GetType("FreePressIde.Fdcl.AutoCAD.OdclBinary", true);
                var decode = odcl.GetMethod("TryDecodeToText", BindingFlags.Public | BindingFlags.Static);
                string dir = args.Length > 1 ? args[1] : @"D:\FreePress\ODCL";
                foreach (string file in Directory.GetFiles(dir, "*.odcl"))
                {
                    object[] p = { file, null, null };
                    bool ok = (bool)decode.Invoke(null, p);
                    string text = p[1] as string;
                    Console.WriteLine(Path.GetFileName(file) + " -> " + (ok ? "OK len=" + (text == null ? 0 : text.Length) : "FAIL " + p[2]));
                    if (ok && text != null)
                    {
                        string head = text.Replace("\r", " ").Replace("\n", " ");
                        if (head.Length > 160) head = head.Substring(0, 160);
                        Console.WriteLine("    " + head);
                    }
                }
                return;
            }

            if (args.Length > 0 && args[0] == "writebootstrap")
            {
                _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
                Type ext = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclExtension", true);
                string path = (string)ext.GetMethod("WriteBootstrapFile", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
                string body = File.ReadAllText(path);
                Console.WriteLine("bootstrap: " + path + " bytes=" + body.Length
                    + " defunTotal=" + System.Text.RegularExpressions.Regex.Matches(body, @"\(defun ").Count);
                return;
            }

            if (args.Length > 0 && args[0] == "shims")
            {
                _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
                Type ext = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclExtension", true);
                string lisp = (string)ext.GetMethod("BuildDclShims", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
                string file = Path.Combine(Path.GetTempPath(), "fdcl_dcl_shims.lsp");
                File.WriteAllText(file, lisp, new System.Text.UTF8Encoding(false));
                int defuns = System.Text.RegularExpressions.Regex.Matches(lisp, @"\(defun dcl-").Count;
                int dashes = System.Text.RegularExpressions.Regex.Matches(lisp, @"\(defun dcl_").Count;
                Console.WriteLine("shim file: " + file + " bytes=" + lisp.Length + " defun(dash)=" + defuns + " defun(underscore)=" + dashes);
                return;
            }

            if (args.Length > 0 && args[0] == "dcltest")
            {
                _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
                Type api = _asm.GetType("FreePressIde.Fdcl.AutoCAD.DclCompatApi", true);
                Console.WriteLine("DclCompatApi loaded: " + (api != null));
                var table = _asm.GetType("FreePressIde.Fdcl.AutoCAD.OdclFunctionTable", true);
                Console.WriteLine("table count: " + table.GetProperty("Count", BindingFlags.Public | BindingFlags.Static).GetValue(null));
                var unsupported = api.GetProperty("UnsupportedNames", BindingFlags.Public | BindingFlags.Static).GetValue(null);
                Console.WriteLine("unsupported tracked: " + unsupported);
                return;
            }

            if (args.Length > 0 && args[0] == "perf")
            {
                _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
                Type bench = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclPerfBench", true);
                try
                {
                    MethodInfo run = bench.GetMethod("Run", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    Console.WriteLine((string)run.Invoke(null, null));
                }
                catch (Exception ex)
                {
                    Exception inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                    Console.WriteLine("perf threw: " + inner.GetType().Name + ": " + inner.Message);
                    Console.WriteLine(inner.StackTrace);
                }
                return;
            }

            if (args.Length > 0 && args[0] == "selftest")
            {
                foreach (string cadDll in new[] { "accoremgd.dll", "acdbmgd.dll", "acmgd.dll", "AdWindows.dll" })
                {
                    try { Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, cadDll)); }
                    catch (Exception pex) { Console.WriteLine("preload " + cadDll + " -> " + pex.GetType().Name + ": " + pex.Message); }
                }
                _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
                Type testType = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclSelfTest", true);
                try
                {
                    MethodInfo headless = testType.GetMethod("RunHeadless", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    MethodInfo run = headless ?? testType.GetMethod("Run", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    string report = (string)run.Invoke(null, null);
                    Console.WriteLine(report);
                }
                catch (Exception ex)
                {
                    Exception inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                    Console.WriteLine("selftest threw: " + inner.GetType().Name + ": " + inner.Message);
                    if (inner is FileNotFoundException fnf && !string.IsNullOrEmpty(fnf.FusionLog)) Console.WriteLine(fnf.FusionLog);
                    if (inner is FileNotFoundException fnf2) Console.WriteLine("missing file: " + fnf2.FileName);
                    Console.WriteLine(inner.StackTrace);
                }
                return;
            }

            string themeName = args.Length > 0 ? args[0] : "light";
            string outPath = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "fdcl_" + themeName + ".png");
            bool realWindow = themeName == "form" || themeName == "formdark" || themeName == "form2";
            if (themeName == "formdark") themeName = "dark";
            else if (themeName == "form" || themeName == "form2") themeName = "light";
            bool demoPlaceholder = args.Length > 0 && args[0] == "form2";

            _asm = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.Fdcl.dll"));
            Type controlType = _asm.GetType("FreePressIde.Fdcl.FdclControl", true);
            Type controlEnum = _asm.GetType("FreePressIde.Fdcl.FdclControlType", true);
            Type themeType = _asm.GetType("FreePressIde.Fdcl.FdclTheme", true);
            Type hostType = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclFormHost", true);
            Type builderType = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclUiBuilder", true);

            // 主题
            object theme = themeType.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { themeName });
            PropertyInfo current = themeType.GetProperty("Current", BindingFlags.Public | BindingFlags.Static);
            current.SetValue(null, theme, null);

            // 对话框
            object dialog = Activator.CreateInstance(controlType, new object[] { Enum.Parse(controlEnum, "Dialog") });
            SetField(dialog, "Name", "UiForm1");
            Set(dialog, "Title", "参数设置 — Fdcl 动态界面");
            Set(dialog, "Width", 460.0);
            Set(dialog, "Height", 320.0);

            // 控件（绝对坐标，和 LISP 里 (fdcl:ui-add ...) 完全一致）
            Add(dialog, controlType, controlEnum, "Label", "lb1", 18, 18, 220, 22, "长度 (mm):");
            Add(dialog, controlType, controlEnum, "TextBox", "len", 18, 44, 200, 30, "100");
            Add(dialog, controlType, controlEnum, "Label", "lb2", 240, 18, 200, 22, "材料:");
            Add(dialog, controlType, controlEnum, "ComboBox", "mat", 240, 44, 190, 30, null);
            Add(dialog, controlType, controlEnum, "CheckBox", "smooth", 18, 86, 200, 24, "圆角过渡");
            Add(dialog, controlType, controlEnum, "CheckBox", "mirror", 18, 112, 200, 24, "镜像特征");
            Add(dialog, controlType, controlEnum, "Label", "lb3", 18, 146, 120, 22, "圆角半径:");
            Add(dialog, controlType, controlEnum, "Slider", "radius", 140, 150, 260, 24, null);
            Add(dialog, controlType, controlEnum, "Label", "lb4", 18, 190, 200, 22, "预览进度:");
            Add(dialog, controlType, controlEnum, "ProgressBar", "bar", 18, 214, 400, 10, null);
            Add(dialog, controlType, controlEnum, "Button", "cancel", 250, 258, 92, 34, "取消");
            Add(dialog, controlType, controlEnum, "Button", "ok", 352, 258, 92, 34, "确定");
            Set(FindChild(dialog, "radius"), "Value", 6.0);
            Set(FindChild(dialog, "bar"), "Value", 62.0);

            // host + 渲染
            object host = Activator.CreateInstance(hostType, true);
            SetField(host, "ProjectKey", "ui:1");
            SetField(host, "FormName", "UiForm1");
            SetField(host, "Dialog", dialog);

            MethodInfo build = builderType.GetMethod("Build",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            FrameworkElement root = (FrameworkElement)build.Invoke(null, new object[] { dialog, host });

            Window window;
            if (realWindow)
            {
                try
                {
                if (demoPlaceholder)
                {
                    // 验占位提示 + 选项列表（走 ApplyInitialValues）
                    Set(FindChild(dialog, "len"), "Value", "");
                    Set(FindChild(dialog, "len"), "Label", "");
                    Set(FindChild(dialog, "len"), "Placeholder", "输入板料厚度，如 1.2");
                    Set(FindChild(dialog, "mat"), "List", "S135081|S355MC|HC800LA");
                    Set(FindChild(dialog, "mat"), "Value", "1");
                }
                // 走真实入口 FdclFormHost.Show，验窗口尺寸/主题/不可调整大小
                Type projectType = _asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclProjectInfo", true);
                object project = Activator.CreateInstance(projectType);
                object doc = Activator.CreateInstance(_asm.GetType("FreePressIde.Fdcl.FdclDocument", true));
                ((System.Collections.IList)doc.GetType().GetField("Dialogs").GetValue(doc)).Add(dialog);
                SetField(project, "Key", "ui:1");
                SetField(project, "LoadedPath", "(lisp)");
                SetField(project, "RequestedPath", "(lisp)");
                SetField(project, "Format", "fdcl");
                SetField(project, "Doc", doc);
                if (dialog.GetType().GetProperty("Name") != null) { }
                Set(dialog, "Resizable", "0");

                MethodInfo show = null;
                foreach (MethodInfo m in hostType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (m.Name == "Show" && m.GetParameters().Length == 3) { show = m; break; }
                }
                if (show == null)
                {
                    Console.WriteLine("form mode skipped: FdclFormHost.Show 未找到");
                    return;
                }
                object[] showArgs = new object[] { project, dialog, null };
                object shownHost = show.Invoke(null, showArgs);
                if (shownHost == null)
                {
                    Console.WriteLine("show failed: " + showArgs[2]);
                    return;
                }
                PropertyInfo windowProp = shownHost.GetType().GetProperty("Window", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                object windowValue = windowProp != null
                    ? windowProp.GetValue(shownHost, null)
                    : shownHost.GetType().GetField("Window", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(shownHost);
                if (windowValue == null)
                {
                    Console.WriteLine("form mode skipped: 宿主没有 Window 成员");
                    return;
                }
                window = (Window)windowValue;
                window.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
                Thread.Sleep(400);
                window.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
                }
                catch (Exception ex)
                {
                    Exception inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                    Console.WriteLine("form mode failed: " + inner.GetType().Name + ": " + inner.Message + Environment.NewLine + inner.StackTrace);
                    return;
                }
            }
            else
            {
                window = new Window
                {
                    Title = "Fdcl 动态界面预览",
                    Content = root,
                    Width = 480,
                    Height = 366,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen,
                    Background = Brushes.Transparent,
                    WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize,
                    ShowInTaskbar = false
                };
                themeType.GetMethod("Apply", BindingFlags.Public | BindingFlags.Instance).Invoke(theme, new object[] { window });

                window.Show();
                window.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
                Thread.Sleep(300);
                window.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            }

            var bitmap = new RenderTargetBitmap(
                (int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight),
                96, 96, PixelFormats.Pbgra32);
            bitmap.Render(window);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (FileStream fs = File.Create(outPath))
            {
                encoder.Save(fs);
            }
            window.Close();
            Console.WriteLine("saved=" + outPath + " size=" + bitmap.PixelWidth + "x" + bitmap.PixelHeight);
        }

        private static void Set(object control, string name, object value)
        {
            control.GetType().GetMethod("Set").Invoke(control, new object[] { name, value, "常用" });
        }

        private static void SetField(object target, string name, object value)
        {
            FieldInfo f = target.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (f != null) f.SetValue(target, value);
        }

        private static object Field(object target, string name)
        {
            FieldInfo f = target.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance);
            return f == null ? null : f.GetValue(target);
        }

        /// <summary>ControlTypes.h 的类型名（events 命令显示用）。</summary>
        private static string TypeLabel(int typeId)
        {
            switch (typeId)
            {
                case 0: return "Form";
                case 1: return "Form";          // 项目里表单实体是 type=1
                case 2: return "Label";
                case 3: return "TextButton";
                case 4: return "GraphicButton";
                case 5: return "Frame";
                case 6: return "TextBox";
                case 7: return "CheckBox";
                case 8: return "OptionButton";
                case 9: return "ComboBox";
                case 10: return "ListBox";
                case 11: return "ScrollBar";
                case 12: return "Slider";
                case 13: return "PictureBox";
                case 14: return "TabStrip";
                case 15: return "Calendar";
                case 16: return "Tree";
                case 17: return "Rectangle";
                case 18: return "ProgressBar";
                case 19: return "SpinButton";
                case 20: return "Hyperlink";
                case 21: return "AngleSlider";
                case 22: return "BlockView";
                case 23: return "SlideView";
                case 24: return "Html";
                case 25: return "DwgPreview";
                case 26: return "ListView";
                case 27: return "BlockList";
                case 28: return "OptionList";
                case 29: return "ActiveX";
                case 30: return "DwgList";
                case 31: return "Animation";
                case 32: return "ImageComboBox";
                case 33: return "Grid";
                case 34: return "Splitter";
                case 35: return "Hatch";
                case 36: return "FileExplorer";
                default: return "type" + typeId;
            }
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        // ---------- 真实按键注入（keytest 用） ----------

        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_WHEEL = 0x0800;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, UIntPtr dwExtraInfo);

        private static bool IsAlive(object host) { try { return (bool)host.GetType().GetProperty("IsAlive").GetValue(host); } catch { return false; } }

        private static bool Has(string[] list, string value)
        {
            foreach (string s in list) if (string.Equals(s.Trim(), value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static void SendKeyDown(byte vk) { keybd_event(vk, 0, 0, UIntPtr.Zero); }
        private static void SendKeyUp(byte vk) { keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero); }
        private static void SendKey(byte vk) { SendKeyDown(vk); SendKeyUp(vk); }
        private static void SendMouse(uint flag) { mouse_event(flag, 0, 0, 0, UIntPtr.Zero); }
        private static void SendWheel(int delta) { mouse_event(MOUSEEVENTF_WHEEL, 0, 0, (uint)delta, UIntPtr.Zero); }

        /// <summary>处理掉 WPF 消息队列里的输入事件。</summary>
        private static void Pump(System.Windows.Window window)
        {
            for (int i = 0; i < 6; i++)
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                    new Action(() => { }), System.Windows.Threading.DispatcherPriority.Input);
                System.Threading.Thread.Sleep(60);
            }
        }

        private static void DumpTree(DependencyObject node, int depth, ref int budget)
        {
            if (node == null || budget <= 0) return;
            budget--;
            var fe = node as FrameworkElement;
            string label = node.GetType().Name;
            if (fe != null)
            {
                label += " " + (int)fe.ActualWidth + "x" + (int)fe.ActualHeight;
                if (System.Windows.Media.VisualTreeHelper.GetParent(node) is System.Windows.Controls.Canvas)
                    label += " @" + (int)System.Windows.Controls.Canvas.GetLeft(fe) + "," + (int)System.Windows.Controls.Canvas.GetTop(fe);
                var c = fe as System.Windows.Controls.Control;
                if (c != null)
                    label += " bg=" + Br(c.Background) + " fg=" + Br(c.Foreground) + (c.Style == null ? " STYLE=null" : "");
                var tb = fe as System.Windows.Controls.TextBlock;
                if (tb != null)
                    label += " fg=" + Br(tb.Foreground) + " t=" + (tb.Text != null && tb.Text.Length > 12 ? tb.Text.Substring(0, 12) : tb.Text);
            }
            Console.WriteLine(new string(' ', depth * 2) + label);
            int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++) DumpTree(System.Windows.Media.VisualTreeHelper.GetChild(node, i), depth + 1, ref budget);
            if (count == 0)
            {
                foreach (object child in LogicalTreeHelper.GetChildren(node))
                {
                    var dep = child as DependencyObject;
                    if (dep != null) DumpTree(dep, depth + 1, ref budget);
                }
            }
        }

        private static string Br(System.Windows.Media.Brush b)
        {
            var s = b as System.Windows.Media.SolidColorBrush;
            if (s == null) return b == null ? "-" : b.GetType().Name;
            return "#" + s.Color.R.ToString("X2") + s.Color.G.ToString("X2") + s.Color.B.ToString("X2");
        }

        /// <summary>COLORREF(0x00BBGGRR) → #RRGGBB。</summary>
        private static string Hex32(object v)
        {
            if (!(v is uint)) return "" + v;
            uint c = (uint)v;
            return "#" + (c & 0xFF).ToString("X2") + ((c >> 8) & 0xFF).ToString("X2") + ((c >> 16) & 0xFF).ToString("X2");
        }

        private static object FindChild(object dialog, string key)
        {
            Type t = dialog.GetType();
            var children = (System.Collections.IEnumerable)t.GetField("Children").GetValue(dialog);
            foreach (object child in children)
            {
                FieldInfo kf = t.GetField("Key");
                if (string.Equals((string)kf.GetValue(child), key, StringComparison.OrdinalIgnoreCase)) return child;
                object nested = FindChild(child, key);
                if (nested != null) return nested;
            }
            return null;
        }

        private static void Add(object parent, Type controlType, Type controlEnum,
                                string typeName, string key, double x, double y, double w, double h, string label)
        {
            object child = Activator.CreateInstance(controlType, new object[] { Enum.Parse(controlEnum, typeName) });
            SetField(child, "Key", key);
            SetField(child, "Name", key);
            Set(child, "Left", x);
            Set(child, "Top", y);
            Set(child, "Width", w);
            Set(child, "Height", h);
            if (label != null) Set(child, "Label", label);
            parent.GetType().GetMethod("AddChild").Invoke(parent, new object[] { child });
        }
    }
}
