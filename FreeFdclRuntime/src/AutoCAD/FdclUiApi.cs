using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Interop;
// 平台命名空间（Autodesk.AutoCAD / ZwSoft.ZwCAD / Gssoft.Gscad）由 PlatformUsings.cs 统一映射。

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// Fdcl 专有的「代码即界面」API —— 不写 .odcl / .dcl / .fdcl 文件，
    /// 直接用 AutoLISP 建窗口、加控件、绑定 LISP 回调：
    ///
    ///   (setq f (fdcl:ui-new "参数设置" 420 260 "theme=dark" "accent=#3B82F6"))
    ///   (fdcl:ui-add f "label"    "lb1" 16 16 200 22 "长度 (mm):")
    ///   (fdcl:ui-add f "textbox"  "len" 16 42 180 30 "100" "radius=8")
    ///   (fdcl:ui-add f "button"   "ok"  250 200 90 32 "确定" "accent=#22C55E")
    ///   (fdcl:ui-on  f "ok" "click" "c:MyOkHandler")
    ///   (fdcl:ui-show f)
    ///
    ///   (defun c:MyOkHandler ()
    ///     (princ (strcat "\n长度=" (fdcl:ui-value f "len")))
    ///     (fdcl:ui-close f "ok"))
    ///
    /// 坐标是 DIP（1/96 英寸），和 ODCL 一致；主题、圆角、强调色、内边距是
    /// Fdcl 专有扩展，DCL/ODCL 里没有这些概念。
    /// </summary>
    public static partial class FdclUiApi
    {
        private sealed class UiForm
        {
            public string Key;
            public string Title;
            public FdclControl Dialog;
            public FdclProjectInfo Project;
            public FdclFormHost Host;

            /// <summary>独立界面宿主（进程隔离）连接；非空时窗口不在 CAD 进程里。</summary>
            public FdclIpcForm Ipc;
            public bool Shown;
            public readonly Dictionary<string, string> Handlers =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            /// <summary>窗口还没显示时登记的键位（键名, 目标控件），ui-show 后统一挂上去。</summary>
            public readonly List<KeyValuePair<string, string>> PendingKeys =
                new List<KeyValuePair<string, string>>();

            /// <summary>key → 控件索引（惰性构建；增删控件时置空，ui-set/ui-get 高频路径免去每次深搜）。</summary>
            public Dictionary<string, FdclControl> ControlIndex;
        }

        private static readonly Dictionary<string, UiForm> Forms =
            new Dictionary<string, UiForm>(StringComparer.OrdinalIgnoreCase);
        private static int _seq;

        /// <summary>宿主 input 取消标记（与 FreeFdclHost.HostIpc.CancelMarker 同一值）。</summary>
        private const string HostCancelMarker = "\u0001cancel";

        /// <summary>当前等待窗所在的宿主连接（ui-wait 记录，ui-wait-end 关闭）。</summary>
        private static FdclIpcForm _waitIpc;

        /// <summary>上次命中的存活宿主连接（提示/输入/等待高频调用时免去遍历哈希表与进程探测）。</summary>
        private static FdclIpcForm _liveIpcCache;

        /// <summary>找一个还活着的独立宿主连接（提示/输入/等待等全局小窗走它）。</summary>
        private static FdclIpcForm FindLiveIpc()
        {
            FdclIpcForm cached = _liveIpcCache;
            if (cached != null && !cached.Closed && cached.IsAlive)
                return cached;
            _liveIpcCache = null;
            foreach (UiForm f in Forms.Values)
            {
                if (f.Ipc != null && f.Ipc.IsAlive && !f.Ipc.Closed)
                {
                    _liveIpcCache = f.Ipc;
                    return f.Ipc;
                }
            }
            return null;
        }

        /// <summary>
        /// (fdcl:ui-isolation) / (fdcl:ui-isolation "inline"|"process")
        /// 控制对话框是放独立进程（默认，CAD 不受界面异常影响）还是老的在 CAD 进程内显示。
        /// </summary>
        [LispFunction("fdcl:ui-isolation")]
        public static ResultBuffer UiIsolation(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-isolation", args);
                string mode;
                if (a.TakeText(out mode, true) && !string.IsNullOrEmpty(mode))
                {
                    string m = mode.Trim().ToLowerInvariant();
                    FdclIpc.Enabled = !(m == "inline" || m == "inproc" || m == "0" || m == "off" || m == "cad");
                }
                return Lisp.ToStr(FdclIpc.Enabled ? "process" : "inline");
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-isolation", ex);
        }
    }

        /// <summary>(fdcl:ui-pump) —— 手动把独立宿主推来的事件转成 LISP 回调（平时空闲泵自动做）。</summary>
        [LispFunction("fdcl:ui-pump")]
        public static ResultBuffer UiPump(ResultBuffer args)
        {
        try
        {

                return Lisp.ToInt(FdclIpc.Drain());
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-pump", ex);
        }
    }

        /// <summary>(fdcl:diag) —— 卡住时看一眼 CAD 的命令状态与待发事件数。</summary>
        [LispFunction("fdcl:diag")]
        public static ResultBuffer UiDiag(ResultBuffer args)
        {
            string text = FdclIpc.Diagnose();
            Lisp.Write("\n[Fdcl] " + text);
            return Lisp.ToStr(text);
        }

        // ---------------- 建窗口 ----------------

        /// <summary>
        /// (fdcl:prewarm) —— 手动预热独立界面宿主。命令一开始就调用，
        /// 等 ui-show 时宿主早已就绪，界面秒开。重复调用无副作用。
        /// </summary>
        [LispFunction("fdcl:prewarm")]
        public static ResultBuffer UiPrewarm(ResultBuffer args)
        {
        try
        {

                try
                {
                    FdclIpc.Prewarm();
                    return Lisp.ToT();
                }
                catch (Exception ex)
                {
                    Lisp.Write("; fdcl:prewarm: " + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:prewarm", ex);
        }
    }

        [LispFunction("fdcl:ui-new")]
        public static ResultBuffer UiNew(ResultBuffer args)
        {
        try
        {

                // 顺手把热宿主拉起来：LISP 通常是「先建界面 → 再等用户操作 → 再 ui-show」，
                // 这段时间足够宿主完成冷启动，ui-show 就走热路径（100~200ms）。
                try { FdclIpc.Prewarm(); } catch { }

                var a = new ArgReader("fdcl:ui-new", args);
                string title;
                if (!a.TakeText(out title)) title = "Fdcl";
                int width = 360, height = 240;
                a.TakeInt(out width, true);
                a.TakeInt(out height, true);

                var dialog = new FdclControl(FdclControlType.Dialog)
                {
                    Name = "UiForm" + (_seq + 1).ToString(CultureInfo.InvariantCulture)
                };
                dialog.Set("Title", title);
                if (width > 0) dialog.Set("Width", (double)width);
                if (height > 0) dialog.Set("Height", (double)height);

                ApplyKeyValueArgs(dialog, args, 2);

                var form = new UiForm
                {
                    Key = "ui:" + (++_seq).ToString(CultureInfo.InvariantCulture),
                    Title = title,
                    Dialog = dialog
                };
                var doc = new FdclDocument();
                doc.Dialogs.Add(dialog);
                form.Project = new FdclProjectInfo
                {
                    Key = form.Key,
                    LoadedPath = "(lisp)",
                    RequestedPath = "(lisp)",
                    Format = "fdcl",
                    Doc = doc
                };
                Forms[form.Key] = form;
                return Lisp.ToStr(form.Key);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-new", ex);
        }
    }

        // ---------------- 加控件 ----------------

        [LispFunction("fdcl:ui-add")]
        public static ResultBuffer UiAdd(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-add", args);
                string formKey, typeName, key;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                if (!a.TakeText(out typeName)) return Lisp.ToNil();
                if (!a.TakeText(out key)) return Lisp.ToNil();
                int x, y, w, h;
                if (!a.TakeInt(out x)) return Lisp.ToNil();
                if (!a.TakeInt(out y)) return Lisp.ToNil();
                if (!a.TakeInt(out w)) return Lisp.ToNil();
                if (!a.TakeInt(out h)) return Lisp.ToNil();
                string label;
                a.TakeText(out label, true);

                UiForm form;
                if (!Forms.TryGetValue(formKey, out form))
                {
                    OdclError.ReportArgument("fdcl:ui-add", 0, ArgFault.NoObject);
                    return Lisp.ToNil();
                }
                if (form.Shown)
                {
                    Lisp.Write("; fdcl:ui-add: 窗口已显示，先 (fdcl:ui-close) 再重建控件");
                    return Lisp.ToNil();
                }

                FdclControlType type = ParseType(typeName);
                var control = new FdclControl(type) { Key = key, Name = key };
                control.Set("Left", (double)x);
                control.Set("Top", (double)y);
                control.Set("Width", (double)w);
                control.Set("Height", (double)h);
                if (!string.IsNullOrEmpty(label)) control.Set("Label", label);
                ApplyKeyValueArgs(control, args, a.Cursor);
                form.Dialog.AddChild(control);
                form.ControlIndex = null;
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-add", ex);
        }
    }

        // ---------------- 显示 / 关闭 ----------------

        [LispFunction("fdcl:ui-show")]
        public static ResultBuffer UiShow(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-show", args);
                string formKey;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();
                FdclSession.Log("ui-show 进入 " + formKey + "，isolation=" + FdclIpc.Enabled
                                + "，host=" + FdclIpc.HostExePath);
                if (form.Shown && form.Host != null && form.Host.IsAlive) return Lisp.ToT();
                if (form.Shown && form.Ipc != null && form.Ipc.IsAlive)
                {
                    FdclIpc.Request(form.Ipc, "activate");
                    return Lisp.ToT();
                }

                form.Shown = true;

                // ① 首选独立进程宿主：CAD 只保住数据与回调，界面崩了也不连带 CAD
                if (FdclIpc.Enabled)
                {
                    string ipcError;
                    FdclIpcForm ipc = null;
                    try
                    {
                        ipc = FdclIpc.Start(new FdclIpcForm
                        {
                            FormKey = form.Key,
                            FormPath = (form.Project != null ? form.Project.Key : "") + "/" + form.Dialog.Name,
                            ProjectKey = form.Project != null ? form.Project.Key : "",
                            FormName = form.Dialog.Name
                        }, form.Dialog, BuildKeySpec(form, form.Dialog), null, out ipcError);
                    }
                    catch (Exception ex)
                    {
                        ipcError = ex.ToString();
                        FdclSession.Log("独立界面启动异常：" + ex);
                    }

                    if (ipc != null)
                    {
                        form.Ipc = ipc;
                        // 独立界面：ui-on 通常发生在 ui-show 之前，那时 form.Ipc 还是 null，
                        // 回调只记在 form.Handlers 里。这里必须补登记到 FdclIpc 的登记表，
                        // 否则宿主推回的事件在 CAD 侧查不到用户函数，表现就是"点控件没反应"。
                        RegisterIpcHandlers(form);
                        ipc.ClosedEvent += delegate { form.Shown = false; };
                        ipc.ValueReceived += delegate (string k, string v)
                        {
                            FdclControl c = FindControl(form, k);
                            if (c != null && !string.IsNullOrEmpty(v)) c.Set("Value", v);
                        };
                        Dispatch(form, "*", "init");
                        return Lisp.ToT();
                    }
                    FdclSession.Log("独立界面启动失败：" + ipcError);

                    // 隔离模式开着的时候，绝不退回「在 CAD 进程里造 WPF 窗口」：
                    // 那条路会把 AutoCAD 主线程顶住（界面出不来、CAD 一直忙），
                    // 正是要避免的连带故障。这里宁可报个清楚的失败，让用户重试。
                    try { form.Shown = false; } catch { }
                    Lisp.Write("[Fdcl] 界面宿主没有就绪（" + (ipcError ?? "未知原因")
                               + "）。已放弃打开，AutoCAD 未受影响，可直接重试命令。");
                    return Lisp.ToNil();
                }

                // ② 兜底：老路径，在 CAD 进程里建窗口
                // 这条路径在命令执行期间直接造 WPF 窗口，历史上偶发 eInvalidInput；包一层，
                // 失败就老老实实报 nil，绝不把异常抛回 CAD（抛回去 AutoCAD 会直接断命令甚至崩）。
                string error;
                FdclFormHost host = null;
                try
                {
                    host = FdclFormHost.Show(form.Project, form.Dialog, out error);
                }
                catch (Exception ex)
                {
                    error = ex.GetType().Name + ": " + ex.Message;
                    FdclSession.Log("进程内建窗异常（已拦下）：" + ex);
                }
                if (host == null)
                {
                    FdclSession.Log("fdcl:ui-show 失败 " + formKey + "：" + error);
                    form.Shown = false;
                    return Lisp.ToNil();
                }
                form.Host = host;

                try
                {
                    // 主题已在 BuildCore 按表单自己的 theme 属性套好（含显式颜色回填），
                    // 这里再 Apply 一遍 Current 既会重复遍历整棵树，也会把表单指定的主题盖掉。
                    ApplyWindowOptions(form.Dialog, host.Window);
                }
                catch (Exception ex)
                {
                    FdclSession.Log("ui-show 窗口选项应用失败：" + ex.Message);
                }

                WireHandlers(form);
                Dispatch(form, "*", "init");
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-show", ex);
        }
    }

        /// <summary>把表单上已登记的回调同步到「独立界面」的登记表（key#event → 用户函数）。</summary>
        private static void RegisterIpcHandlers(UiForm form)
        {
            if (form == null || form.Handlers.Count == 0) return;
            string formPath = (form.Project != null ? form.Project.Key : "") + "/" + form.Dialog.Name;
            foreach (KeyValuePair<string, string> pair in form.Handlers)
            {
                int hash = pair.Key.IndexOf('#');
                if (hash <= 0) continue;
                FdclIpc.Register(formPath, pair.Key.Substring(0, hash),
                                 pair.Key.Substring(hash + 1), pair.Value);
            }
        }

        /// <summary>把表单级键位整理成宿主能读的形式（只在需要时算一次）。</summary>
        private static List<KeyValuePair<string, string>> BuildKeySpec(UiForm form, FdclControl dialog)
        {
            var keys = new List<KeyValuePair<string, string>>();
            if (form.PendingKeys.Count > 0) keys.AddRange(form.PendingKeys);
            form.PendingKeys.Clear();
            return keys;
        }

        [LispFunction("fdcl:ui-close")]
        public static ResultBuffer UiClose(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-close", args);
                string formKey;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                string reason;
                a.TakeText(out reason, true);
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();

                try
                {
                    if (form.Host != null) form.Host.Close(string.IsNullOrEmpty(reason) ? "close" : reason);
                    if (form.Ipc != null) FdclIpc.Close(form.Ipc, string.IsNullOrEmpty(reason) ? "close" : reason);
                }
                catch (Exception ex)
                {
                    FdclSession.Log("ui-close 失败：" + ex.Message);
                }
                Dispatch(form, "*", "close");
                form.Shown = false;
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-close", ex);
        }
    }

        /// <summary>
        /// (fdcl:ui-hide 表单) —— 只把窗口藏起来，控件、已填的值、绑定的键位全部保留，
        /// 让 LISP 有机会在命令行上让用户去图上点选；(fdcl:ui-show 表单) 再显示回来。
        /// 用于「拾取对象取图层」这类必须先腾开窗口的交互。
        /// </summary>
        [LispFunction("fdcl:ui-hide")]
        public static ResultBuffer UiHide(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-hide", args);
                string formKey;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();
                try
                {
                    if (form.Ipc != null) FdclIpc.Request(form.Ipc, "hide");
                    else if (form.Host != null && form.Host.Window != null) form.Host.Window.Hide();
                    return Lisp.ToT();
                }
                catch (Exception ex)
                {
                    FdclSession.Log("ui-hide 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-hide", ex);
        }
    }

        // ---------------- 属性 / 值 / 事件 ----------------

        [LispFunction("fdcl:ui-set")]
        public static ResultBuffer UiSet(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-set", args);
                string formKey, key, name;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                if (!a.TakeText(out key)) return Lisp.ToNil();
                if (!a.TakeText(out name)) return Lisp.ToNil();
                string value;
                if (!a.TakeText(out value)) return Lisp.ToNil();

                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();

                if (form.Ipc != null && form.Ipc.IsAlive)
                {
                    // 属性统一转给宿主走 FdclFormHost.SetProperty（与进程内口径一致），
                    // 不再只放行 5 个属性、其余一律"暂不支持"。
                    string prop = name.Trim().ToLowerInvariant();
                    bool ok = FdclIpc.Request(form.Ipc, "set", key, prop, value) != null;
                    if (ok && (prop == "value" || prop == "text"))
                        form.Ipc.FinalValues[key] = value;
                    FdclControl target = FindControl(form, key);
                    if (ok && target != null) target.Set(name, value);
                    if (!ok)
                    {
                        // 宿主不支持该属性 / 控件不在宿主里：明确回 nil，不静默假装成功
                        Lisp.Write("; fdcl:ui-set: 宿主不支持属性或控件不存在：" + name + " / " + key);
                        return Lisp.ToNil();
                    }
                    return Lisp.ToT();
                }

                if (form.Host == null || !form.Host.IsAlive)
                {
                    FdclControl c = FindControl(form, key);
                    if (c == null) { a.ReportMissingObject(); return Lisp.ToNil(); }
                    c.Set(name, value);
                    return Lisp.ToT();
                }

                if (string.Equals(name, "value", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, "text", StringComparison.OrdinalIgnoreCase))
                {
                    form.Host.WriteValue(key, value);
                    return Lisp.ToT();
                }
                if (string.Equals(name, "enabled", StringComparison.OrdinalIgnoreCase))
                {
                    form.Host.SetEnabled(key, IsOn(value));
                    return Lisp.ToT();
                }
                if (string.Equals(name, "visible", StringComparison.OrdinalIgnoreCase))
                {
                    form.Host.SetVisible(key, IsOn(value));
                    return Lisp.ToT();
                }
                if (string.Equals(name, "focus", StringComparison.OrdinalIgnoreCase))
                {
                    form.Host.SetFocus(key);
                    return Lisp.ToT();
                }
                if (string.Equals(name, "background", StringComparison.OrdinalIgnoreCase))
                {
                    form.Host.SetBackColor(key, value);
                    return Lisp.ToT();
                }
                Lisp.Write("; fdcl:ui-set: 不支持的属性 " + name);
                return Lisp.ToNil();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-set", ex);
        }
    }

        [LispFunction("fdcl:ui-get")]
        public static ResultBuffer UiGet(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-get", args);
                string formKey, key;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                if (!a.TakeText(out key)) return Lisp.ToNil();
                string name;
                a.TakeText(out name, true);
                if (string.IsNullOrEmpty(name)) name = "value";

                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();

                if (form.Ipc != null)
                {
                    string prop = name.ToLowerInvariant();
                    if (prop == "value" || prop == "text")
                    {
                        string cached;
                        if (form.Ipc.FinalValues.TryGetValue(key, out cached))
                            return Lisp.ToStr(cached ?? string.Empty);
                        if (!form.Ipc.IsAlive) return Lisp.ToNil();
                        string v = FdclIpc.Request(form.Ipc, "get", key, "value");
                        return v == null ? Lisp.ToNil() : Lisp.ToStr(v);
                    }
                    if (!form.Ipc.IsAlive) return Lisp.ToNil();
                    if (prop == "enabled")
                    {
                        string v = FdclIpc.Request(form.Ipc, "get", key, "enabled");
                        return v == "1" ? Lisp.ToT() : Lisp.ToNil();
                    }
                    if (prop == "visible")
                    {
                        string v = FdclIpc.Request(form.Ipc, "get", key, "visible");
                        return v == "1" ? Lisp.ToT() : Lisp.ToNil();
                    }
                }

                if (form.Host != null && form.Host.IsAlive)
                {
                    if (string.Equals(name, "value", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(name, "text", StringComparison.OrdinalIgnoreCase))
                    {
                        form.Host.SyncValue(key);
                        return Lisp.ToValue(form.Host.ReadValue(key));
                    }
                    if (string.Equals(name, "enabled", StringComparison.OrdinalIgnoreCase))
                        return form.Host.IsTileEnabled(key) ? Lisp.ToT() : Lisp.ToNil();
                    if (string.Equals(name, "visible", StringComparison.OrdinalIgnoreCase))
                        return form.Host.IsTileVisible(key) ? Lisp.ToT() : Lisp.ToNil();
                }

                FdclControl c = FindControl(form, key);
                if (c == null) return Lisp.ToNil();
                FdclProperty p = c.Get(name);
                return p == null ? Lisp.ToNil() : Lisp.ToValue(p.Value);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-get", ex);
        }
    }

        /// <summary>(fdcl:ui-value form key) —— 取控件当前值（字符串）。</summary>
        [LispFunction("fdcl:ui-value")]
        public static ResultBuffer UiValue(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-value", args);
                string formKey, key;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                if (!a.TakeText(out key)) return Lisp.ToNil();
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToStr(string.Empty);
                if (form.Ipc != null)
                {
                    // 宿主在事件/关闭时都会把控件值推过来；即使窗口已经关掉，
                    // 也先从缓存取最终值，保证 "先 ui-show 再读值" 的老写法仍然可用。
                    string cached;
                    if (form.Ipc.FinalValues.TryGetValue(key, out cached))
                        return Lisp.ToStr(cached ?? string.Empty);
                    if (!form.Ipc.IsAlive) return Lisp.ToStr(string.Empty);
                    // 缓存没有才走同步管道请求；回调里连续取值时不会一卡一卡。
                    string ipcValue = FdclIpc.Request(form.Ipc, "get", key, "value");
                    return Lisp.ToStr(ipcValue ?? string.Empty);
                }
                if (form.Host == null || !form.Host.IsAlive)
                    return Lisp.ToStr(string.Empty);
                form.Host.SyncValue(key);
                object v = form.Host.ReadValue(key);
                return Lisp.ToStr(v == null ? string.Empty : Convert.ToString(v, CultureInfo.InvariantCulture));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-value", ex);
        }
    }

        /// <summary>(fdcl:ui-on form key event handler) —— 绑定 LISP 回调。</summary>
        [LispFunction("fdcl:ui-on")]
        public static ResultBuffer UiOn(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-on", args);
                string formKey, key, name, handler;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                if (!a.TakeText(out key)) return Lisp.ToNil();
                if (!a.TakeText(out name)) return Lisp.ToNil();
                if (!a.TakeText(out handler)) return Lisp.ToNil();

                UiForm form;
                if (!Forms.TryGetValue(formKey, out form))
                {
                    OdclError.ReportArgument("fdcl:ui-on", 0, ArgFault.NoObject);
                    return Lisp.ToNil();
                }
                form.Handlers[key + "#" + name] = handler;

                string formPath = (form.Project != null ? form.Project.Key : "") + "/" + form.Dialog.Name;
                if (form.Ipc != null && form.Ipc.IsAlive)
                {
                    // 独立界面：宿主把事件原名推回来，这边靠登记表换成用户函数
                    FdclIpc.Register(formPath, key, name, handler);
                    return Lisp.ToT();
                }

                if (form.Shown) WireHandlers(form, key);
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-on", ex);
        }
    }

        // ---------------- 数据填充（列表 / 表格 / 树 / 进度） ----------------

        /// <summary>(fdcl:ui-items 表单 "键" '("A" "B" "C") [当前索引]) —— 给 ComboBox / ListBox / CheckedListBox 灌数据。</summary>
        [LispFunction("fdcl:ui-items")]
        public static ResultBuffer UiItems(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-items", args);
                string formKey, key;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                if (!a.TakeText(out key)) return Lisp.ToNil();
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();

                string[] items = Lisp.StringList(args, a.Cursor);
                // 列表在 ResultBuffer 里占多个槽位，选中索引要跳过整个列表再取
                int index = Lisp.Int(args, Lisp.SkipValue(args, a.Cursor), -1);

                // 独立界面模式：控件在宿主进程里，CAD 侧没有本地元素，
                // 必须把 items + 选中索引发给宿主去灌（以前这里返回 nil，下拉框就永远是空的）。
                if (form.Ipc != null && form.Ipc.IsAlive)
                {
                    var payload = new List<string> { key, index.ToString(CultureInfo.InvariantCulture) };
                    if (items != null) payload.AddRange(items);
                    bool ok = FdclIpc.Request(form.Ipc, "items", payload.ToArray()) != null;
                    if (ok && index >= 0)
                        form.Ipc.FinalValues[key] = index.ToString(CultureInfo.InvariantCulture);
                    FdclControl model = FindControl(form, key);
                    if (model != null)
                    {
                        model.Set("items", string.Join("|", items ?? new string[0]));
                        if (index >= 0 && index < (items == null ? 0 : items.Length)) model.Set("value", items[index]);
                    }
                    return ok ? Lisp.ToT() : Lisp.ToNil();
                }

                if (form.Host == null || !form.Host.IsAlive)
                {
                    // 窗口还没显示：先写进模型的 items 属性，显示时由宿主灌进去
                    FdclControl c = FindControl(form, key);
                    if (c == null) return Lisp.ToNil();
                    c.Set("items", string.Join("|", items));
                    if (index >= 0 && index < (items == null ? 0 : items.Length)) c.Set("value", items[index]);
                    return Lisp.ToT();
                }

                FrameworkElement element = form.Host.Tile(key);
                if (element == null) return Lisp.ToNil();

                var combo = element as ComboBox;
                if (combo != null)
                {
                    FdclFormHost.FillItemsBulk(combo, items, true);
                    if (index >= 0 && index < combo.Items.Count) combo.SelectedIndex = index;
                    form.Host.SyncValue(key);
                    return Lisp.ToT();
                }
                var listBox = element as ListBox;
                if (listBox != null)
                {
                    FdclFormHost.FillItemsBulk(listBox, items, true);
                    if (index >= 0 && index < listBox.Items.Count) listBox.SelectedIndex = index;
                    form.Host.SyncValue(key);
                    return Lisp.ToT();
                }
                return Lisp.ToNil();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-items", ex);
        }
    }

        /// <summary>(fdcl:ui-grid 表单 "键" '("列A" "列B") '(("a" "b") ("c" "d"))) —— 一次性灌表头 + 行。</summary>
        [LispFunction("fdcl:ui-grid")]
        public static ResultBuffer UiGrid(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-grid", args);
                string formKey, key;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                if (!a.TakeText(out key)) return Lisp.ToNil();
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();

                TypedValue[] all = Lisp.Arr(args);
                int pos = a.Cursor;
                List<object> columns = ReadNode(all, ref pos);
                List<object> rows = ReadNode(all, ref pos);

                // 进程隔离模式：表头 | 分隔，行换行分隔、单元格 | 分隔
                if (form.Ipc != null && form.Ipc.IsAlive)
                {
                    var cols = new List<string>();
                    if (columns != null)
                        foreach (object o in columns) cols.Add(Convert.ToString(o, CultureInfo.InvariantCulture) ?? "");
                    var rowLines = new List<string>();
                    if (rows != null)
                    {
                        foreach (object r in rows)
                        {
                            var cells = r as List<object>;
                            var parts = new List<string>();
                            if (cells != null)
                                foreach (object cell in cells) parts.Add(Convert.ToString(cell, CultureInfo.InvariantCulture) ?? "");
                            rowLines.Add(string.Join("|", parts));
                        }
                    }
                    bool ok = FdclIpc.Request(form.Ipc, "grid", key,
                                              string.Join("|", cols), string.Join("\n", rowLines)) != null;
                    return ok ? Lisp.ToT() : Lisp.ToNil();
                }

                if (form.Host == null || !form.Host.IsAlive) return Lisp.ToNil();

                var grid = form.Host.Tile(key) as DataGrid;
                if (grid == null) return Lisp.ToNil();

                var table = new System.Data.DataTable();
                if (columns != null)
                {
                    foreach (object col in columns)
                        table.Columns.Add(Convert.ToString(col, CultureInfo.InvariantCulture) ?? "列");
                }
                if (rows != null)
                {
                    foreach (object row in rows)
                    {
                        var cells = row as List<object>;
                        var values = new object[table.Columns.Count];
                        for (int i = 0; i < values.Length; i++)
                            values[i] = cells != null && i < cells.Count
                                ? Convert.ToString(cells[i], CultureInfo.InvariantCulture) : string.Empty;
                        table.Rows.Add(values);
                    }
                }
                grid.AutoGenerateColumns = table.Columns.Count > 0;
                grid.ItemsSource = table.DefaultView;
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-grid", ex);
        }
    }

        /// <summary>(fdcl:ui-tree 表单 "键" '("根" ("子1" ("孙1" "孙2")) "子2")) —— 递归灌树。</summary>
        [LispFunction("fdcl:ui-tree")]
        public static ResultBuffer UiTree(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-tree", args);
                string formKey, key;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                if (!a.TakeText(out key)) return Lisp.ToNil();
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();

                TypedValue[] all = Lisp.Arr(args);
                int pos = a.Cursor;
                List<object> nodes = ReadNode(all, ref pos);

                // 进程隔离模式：把嵌套表拍平成 "depth\ttext" 行，宿主端重建树
                if (form.Ipc != null && form.Ipc.IsAlive)
                {
                    var flat = new List<string>();
                    FlattenTree(nodes, 0, flat);
                    bool ok = FdclIpc.Request(form.Ipc, "tree", key, string.Join("\n", flat)) != null;
                    return ok ? Lisp.ToT() : Lisp.ToNil();
                }

                if (form.Host == null || !form.Host.IsAlive) return Lisp.ToNil();

                var tree = form.Host.Tile(key) as TreeView;
                if (tree == null) return Lisp.ToNil();
                tree.Items.Clear();
                if (nodes != null)
                {
                    foreach (object node in nodes)
                    {
                        TreeViewItem item = BuildTreeItem(node);
                        if (item != null) tree.Items.Add(item);
                    }
                }
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-tree", ex);
        }
    }

        private static TreeViewItem BuildTreeItem(object node)
        {
            if (node == null) return null;
            var list = node as List<object>;
            if (list == null || list.Count == 0)
                return new TreeViewItem { Header = Convert.ToString(node, CultureInfo.InvariantCulture), IsExpanded = true };

            var item = new TreeViewItem { Header = Convert.ToString(list[0], CultureInfo.InvariantCulture), IsExpanded = true };
            for (int i = 1; i < list.Count; i++)
            {
                if (!(list[i] is List<object>)) continue;
                TreeViewItem child = BuildTreeItem(list[i]);
                if (child != null) item.Items.Add(child);
            }
            return item;
        }

        /// <summary>把嵌套表拍平成 "depth\ttext" 行，供进程隔离宿主重建树。</summary>
        private static void FlattenTree(List<object> nodes, int depth, List<string> flat)
        {
            if (nodes == null) return;
            foreach (object node in nodes)
            {
                var list = node as List<object>;
                string text = list != null && list.Count > 0
                    ? Convert.ToString(list[0], CultureInfo.InvariantCulture)
                    : Convert.ToString(node, CultureInfo.InvariantCulture);
                flat.Add(depth.ToString(CultureInfo.InvariantCulture) + "\t" + (text ?? string.Empty));
                if (list != null)
                {
                    var children = new List<object>();
                    for (int i = 1; i < list.Count; i++)
                        if (list[i] is List<object>) children.Add(list[i]);
                    FlattenTree(children, depth + 1, flat);
                }
            }
        }

        /// <summary>(fdcl:ui-progress 表单 "键" 62.5) —— 直接设进度（0-100）。</summary>
        [LispFunction("fdcl:ui-progress")]
        public static ResultBuffer UiProgress(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-progress", args);
                string formKey, key;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                if (!a.TakeText(out key)) return Lisp.ToNil();
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();

                double value = Lisp.Real(args, a.Cursor, 0);
                if (value < 0) value = 0;
                if (value > 100) value = 100;

                // 独立界面模式：进度条控件在宿主进程里，必须把值发过去（以前这里只认 form.Host，
                // 宿主模式下直接返回 nil —— 默认隔离模式下 fdcl:ui-progress 等于没实现）。
                if (form.Ipc != null && form.Ipc.IsAlive)
                {
                    bool ok = FdclIpc.Request(form.Ipc, "progress", key,
                                              value.ToString(CultureInfo.InvariantCulture)) != null;
                    return ok ? Lisp.ToT() : Lisp.ToNil();
                }

                if (form.Host == null || !form.Host.IsAlive) return Lisp.ToNil();
                var bar = form.Host.Tile(key) as ProgressBar;
                if (bar == null) return Lisp.ToNil();
                bar.Value = value;
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-progress", ex);
        }
    }

        // ---------------- 独立小窗：toast / 输入框 / 等待 ----------------

        private static readonly List<Window> ToastWindows = new List<Window>();
        private static Window _waitWindow;

        /// <summary>(fdcl:ui-toast "已保存" ["标题"]) —— 右下角自动消失的提示。</summary>
        [LispFunction("fdcl:ui-toast")]
        public static ResultBuffer UiToast(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-toast", args);
                string text, title;
                if (!a.TakeText(out text)) return Lisp.ToNil();
                a.TakeText(out title, true);
                // 独立界面模式：提示窗起在宿主进程里，和表单同主题、不抢 CAD 焦点，也不怕 WPF 异常拖垮 CAD。
                FdclIpcForm host = FindLiveIpc();
                if (host != null && text != null)
                {
                    if (FdclIpc.Request(host, "toast", text, title ?? string.Empty) != null) return Lisp.ToT();
                }
                try
                {
                    FdclTheme theme = FdclTheme.Current;
                    var label = new TextBlock
                    {
                        Text = text,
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
                    window.Show();
                    ToastWindows.Add(window);

                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
                    timer.Tick += delegate
                    {
                        timer.Stop();
                        try
                        {
                            ToastWindows.Remove(window);
                            window.Close();
                        }
                        catch { }
                    };
                    timer.Start();
                    return Lisp.ToT();
                }
                catch (Exception ex)
                {
                    FdclSession.Log("ui-toast 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-toast", ex);
        }
    }

        /// <summary>(fdcl:ui-input "提示" ["默认值"]) —— 单行输入，返回字符串；取消返回 nil。</summary>
        [LispFunction("fdcl:ui-input")]
        public static ResultBuffer UiInput(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-input", args);
                string prompt, initial;
                if (!a.TakeText(out prompt)) return Lisp.ToNil();
                a.TakeText(out initial, true);
                // 独立界面模式：输入框由宿主进程显示（模态，CAD 侧等待回执；取消返回 nil）。
                FdclIpcForm host = FindLiveIpc();
                if (host != null)
                {
                    string entered = FdclIpc.Request(host, "input", prompt ?? string.Empty, initial ?? string.Empty);
                    if (entered != null)
                        return entered == HostCancelMarker ? Lisp.ToNil() : Lisp.ToStr(entered);
                    // 宿主断开/超时：退回进程内输入框，至少功能不丢
                }
                try
                {
                    FdclTheme theme = FdclTheme.Current;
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
                    panel.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(theme.Foreground) });
                    panel.Children.Add(box);
                    panel.Children.Add(buttons);

                    var window = new Window
                    {
                        Title = "Fdcl 输入",
                        Content = panel,
                        SizeToContent = SizeToContent.WidthAndHeight,
                        ResizeMode = ResizeMode.NoResize,
                        WindowStartupLocation = WindowStartupLocation.CenterOwner,
                        ShowInTaskbar = false
                    };
                    theme.Apply(window);
                    try
                    {
                        IntPtr owner = AcApp.MainWindow != null ? AcApp.MainWindow.Handle : IntPtr.Zero;
                        if (owner != IntPtr.Zero) new WindowInteropHelper(window).Owner = owner;
                    }
                    catch { }
                    box.Focus();
                    box.SelectAll();
                    bool? result = window.ShowDialog();
                    return result == true ? Lisp.ToStr(box.Text) : Lisp.ToNil();
                }
                catch (Exception ex)
                {
                    FdclSession.Log("ui-input 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-input", ex);
        }
    }

        /// <summary>(fdcl:ui-wait "处理中…") —— 无按钮等待窗，配 (fdcl:ui-wait-end) 关闭。</summary>
        [LispFunction("fdcl:ui-wait")]
        public static ResultBuffer UiWait(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-wait", args);
                string text;
                a.TakeText(out text, true);
                // 独立界面模式：等待窗起在宿主进程里，ui-wait-end 发 waitend 关掉。
                FdclIpcForm host = FindLiveIpc();
                if (host != null)
                {
                    if (FdclIpc.Request(host, "wait", text ?? string.Empty) != null)
                    {
                        _waitIpc = host;
                        return Lisp.ToT();
                    }
                }
                try
                {
                    if (_waitWindow != null) return Lisp.ToT();
                    FdclTheme theme = FdclTheme.Current;
                    var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
                    panel.Children.Add(new TextBlock
                    {
                        Text = string.IsNullOrEmpty(text) ? "处理中…" : text,
                        Foreground = new SolidColorBrush(theme.Foreground),
                        Margin = new Thickness(0, 0, 0, 10)
                    });
                    panel.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 6, Width = 260 });
                    var window = new Window
                    {
                        Title = "Fdcl",
                        Content = panel,
                        SizeToContent = SizeToContent.WidthAndHeight,
                        ResizeMode = ResizeMode.NoResize,
                        WindowStyle = WindowStyle.None,
                        AllowsTransparency = true,
                        Background = Brushes.Transparent,
                        ShowInTaskbar = false,
                        Topmost = true,
                        WindowStartupLocation = WindowStartupLocation.CenterOwner
                    };
                    theme.Apply(window);
                    _waitWindow = window;
                    window.Show();
                    return Lisp.ToT();
                }
                catch (Exception ex)
                {
                    FdclSession.Log("ui-wait 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-wait", ex);
        }
    }

        [LispFunction("fdcl:ui-wait-end")]
        public static ResultBuffer UiWaitEnd(ResultBuffer args)
        {
        try
        {

                FdclIpcForm host = _waitIpc;
                _waitIpc = null;
                if (host != null && host.IsAlive && !host.Closed)
                {
                    try { FdclIpc.Request(host, "waitend"); } catch { }
                }
                try
                {
                    if (_waitWindow != null)
                    {
                        _waitWindow.Close();
                        _waitWindow = null;
                    }
                }
                catch { }
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-wait-end", ex);
        }
    }

        // ---------------- 快捷键 / 默认值查询 ----------------

        /// <summary>
        /// (fdcl:ui-key 表单 "esc" "cancel" "mmb" "ok" "ctrl+s" "save")
        /// 任意组「键名 目标控件键」；键名覆盖全部键盘键、修饰组合与鼠标中键/侧键/滚轮/双击。
        /// 兼容旧写法 (fdcl:ui-key 表单 "ok" "cancel")：两个参数时按 enter=较前的、escape=较后的。
        /// </summary>
        [LispFunction("fdcl:ui-key")]
        public static ResultBuffer UiKey(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-key", args);
                string formKey;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();

                var rest = new List<string>();
                string item;
                while (a.TakeText(out item, true))
                    if (item != null) rest.Add(item);

                if (rest.Count == 0) return Lisp.ToNil();

                // 分组：新写法是「键名 目标」成对；旧写法两个参数且第一个不是合法键名 → enter/escape
                var pairs = new List<KeyValuePair<string, string>>();
                FdclKeyBinding.Binding probe;
                if (rest.Count == 2 && !FdclKeyBinding.TryParse(rest[0], out probe))
                {
                    pairs.Add(new KeyValuePair<string, string>("enter", rest[0]));
                    pairs.Add(new KeyValuePair<string, string>("escape", rest[1]));
                }
                else
                {
                    for (int i = 0; i + 1 < rest.Count; i += 2)
                        pairs.Add(new KeyValuePair<string, string>(rest[i], rest[i + 1]));
                }

                int ok = 0;
                foreach (KeyValuePair<string, string> pair in pairs)
                {
                    if (form.Ipc != null && form.Ipc.IsAlive)
                    {
                        if (FdclIpc.Request(form.Ipc, "key", pair.Key, pair.Value) != null) ok++;
                        continue;
                    }
                    if (form.Host == null)
                    {
                        // 窗口还没显示：先校验键名再排队，ui-show 之后统一挂
                        string why;
                        if (!FdclKeyBinding.TryParse(pair.Key, out probe, out why))
                        {
                            FdclSession.Log("fdcl:ui-key 键名无效：" + pair.Key + "（" + why + "）");
                            continue;
                        }
                        form.PendingKeys.Add(pair);
                        ok++;
                    }
                    else if (BindUiKey(form, pair.Key, pair.Value))
                    {
                        ok++;
                    }
                }
                return ok > 0 ? Lisp.ToT() : Lisp.ToNil();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-key", ex);
        }
    }

        /// <summary>ui-show 之后把显示前排队登记的键位挂上去。</summary>
        private static void ApplyPendingKeys(UiForm form)
        {
            if (form == null || form.Host == null || form.PendingKeys.Count == 0) return;
            foreach (KeyValuePair<string, string> pair in form.PendingKeys)
                BindUiKey(form, pair.Key, pair.Value);
            form.PendingKeys.Clear();
        }

        /// <summary>动态界面：键位命中后走自己的派发链（与鼠标点击等价）。</summary>
        private static bool BindUiKey(UiForm form, string spec, string tileKey)
        {
            if (form == null || form.Host == null) return false;
            FdclKeyBinding.Binding b;
            string why;
            if (!FdclKeyBinding.TryParse(spec, out b, out why))
            {
                FdclSession.Log("fdcl:ui-key 键名无效：" + spec + "（" + why + "）");
                return false;
            }
            b.TileKey = tileKey;
            b.Activate = delegate(string k) { TriggerButton(form, k); };
            form.Host.KeyBindings.Add(b);
            Window window = form.Host.Window;
            if (window != null)
                FdclKeyBinding.Attach(window, form.Host.KeyBindings,
                    delegate(string k) { TriggerButton(form, k); },
                    delegate { return false; }, FdclSession.Log);
            FdclSession.Log("ui-key " + b.Spec + " -> " + tileKey);
            return true;
        }

        private static void TriggerButton(UiForm form, string key)
        {
            form.Host.SyncValue(key);
            Dispatch(form, key, "click");
            // 没绑 LISP 回调的按钮按语义直接关窗
            var button = form.Host.Tile(key) as ButtonBase;
            if (button != null && !form.Handlers.ContainsKey(key + "#click"))
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        /// <summary>(fdcl:ui-defaults) —— 列出 FDCL 专有参数的默认值（原版没有的参数）。</summary>
        [LispFunction("fdcl:ui-defaults")]
        public static ResultBuffer UiDefaults(ResultBuffer args)
        {
        try
        {

                return Lisp.ToStrList(FdclDefaults.Describe());
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-defaults", ex);
        }
    }

        // ---------------- 主题 / 提示 ----------------

        /// <summary>(fdcl:ui-theme "dark" | "light" | "classic") —— 切换全局主题并返回主题名。</summary>
        [LispFunction("fdcl:ui-theme")]
        public static ResultBuffer UiTheme(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-theme", args);
                string name;
                a.TakeText(out name, true);
                if (!string.IsNullOrEmpty(name)) FdclTheme.Current = FdclTheme.Parse(name);
                // 已打开的界面同步换肤：宿主表单发 theme，进程内表单直接 Apply。
                foreach (UiForm form in Forms.Values)
                {
                    try
                    {
                        if (form.Ipc != null && form.Ipc.IsAlive && !form.Ipc.Closed)
                        {
                            FdclIpc.Request(form.Ipc, "theme", FdclTheme.Current.Name);
                        }
                        else if (form.Host != null)
                        {
                            form.Host.Theme = FdclTheme.Current;
                            if (form.Host.Window != null && form.Host.Window.IsVisible)
                            {
                                FdclTheme.Current.Apply(form.Host.Window);
                                var sb = FdclTheme.Current.StyleFor("ScrollBar");
                                if (sb != null)
                                    form.Host.Window.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = sb;
                            }
                        }
                    }
                    catch { }
                }
                return Lisp.ToStr(FdclTheme.Current.Name);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-theme", ex);
        }
    }

        /// <summary>(fdcl:ui-message "内容" ["标题"]) —— 现代风格提示框。</summary>
        [LispFunction("fdcl:ui-message")]
        public static ResultBuffer UiMessage(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-message", args);
                string text, title;
                if (!a.TakeText(out text)) return Lisp.ToNil();
                a.TakeText(out title, true);
                // 独立界面模式：提示框在宿主进程显示，不因 WPF 异常拖垮 CAD。
                FdclIpcForm host = FindLiveIpc();
                if (host != null && text != null)
                {
                    if (FdclIpc.Request(host, "message", text, title ?? string.Empty) != null) return Lisp.ToT();
                }
                try
                {
                    MessageBox.Show(text ?? string.Empty,
                                    string.IsNullOrEmpty(title) ? "Fdcl" : title,
                                    MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    FdclSession.Log("ui-message 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-message", ex);
        }
    }

        /// <summary>(fdcl:ui-list) —— 列出当前由 LISP 创建的表单。</summary>
        [LispFunction("fdcl:ui-list")]
        public static ResultBuffer UiList(ResultBuffer args)
        {
        try
        {

                var lines = new List<string>();
                foreach (UiForm form in Forms.Values)
                {
                    lines.Add(form.Key + "|" + form.Title + "|" + (form.Shown ? "1" : "0"));
                }
                return Lisp.ToStrList(lines.ToArray());
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-list", ex);
        }
    }

        // ---------------- 内部 ----------------

        private static void ApplyWindowOptions(FdclControl dialog, Window window)
        {
            if (window == null) return;
            double w = dialog.GetValue("Width", 0.0);
            double h = dialog.GetValue("Height", 0.0);
            if (w > 0 && h > 0)
            {
                window.SizeToContent = SizeToContent.Manual;
                window.Width = w + 16;
                window.Height = h + 40;
            }
            string resizable = dialog.GetText("Resizable");
            if (!string.IsNullOrEmpty(resizable))
            {
                window.ResizeMode = IsOn(resizable) ? ResizeMode.CanResize : ResizeMode.NoResize;
            }
            else
            {
                window.ResizeMode = ResizeMode.NoResize;
            }
            if (IsOn(dialog.GetText("Topmost"))) window.Topmost = true;
        }

        private static void WireHandlers(UiForm form, string onlyKey = null)
        {
            if (form.Host == null) return;
            foreach (KeyValuePair<string, string> pair in form.Handlers)
            {
                int hash = pair.Key.IndexOf('#');
                if (hash <= 0) continue;
                string key = pair.Key.Substring(0, hash);
                string eventName = pair.Key.Substring(hash + 1);
                if (onlyKey != null && !string.Equals(key, onlyKey, StringComparison.OrdinalIgnoreCase)) continue;

                string handler = pair.Value;
                if (key == "*")
                {
                    // 动态表单级事件：Size/Move/鼠标/键盘/焦点。IPC 模式下由
                    // FdclIpc 的 "*" 登记表处理，这里只负责进程内窗口。
                    if (string.Equals(eventName, "timer", StringComparison.OrdinalIgnoreCase))
                    {
                        form.Host.TimerTick += delegate { Dispatch(form, "*", "timer"); };
                        continue;
                    }
                    form.Host.AttachFormEvent(eventName,
                        delegate { Dispatch(form, "*", eventName); });
                    continue;
                }

                FrameworkElement element = form.Host.Tile(key);
                if (element == null) continue;
                switch (eventName.ToLowerInvariant())
                {
                    case "click":
                    {
                        var button = element as ButtonBase;
                        if (button != null)
                        {
                            button.Click += delegate
                            {
                                form.Host.SyncValue(key);
                                Dispatch(form, key, "click");
                            };
                        }
                        break;
                    }
                    case "change":
                    {
                        var box = element as TextBoxBase;
                        if (box != null)
                        {
                            box.TextChanged += delegate { Dispatch(form, key, "change"); };
                        }
                        else
                        {
                            var text = element as TextBox;
                            if (text != null) text.TextChanged += delegate { Dispatch(form, key, "change"); };
                        }
                        break;
                    }
                    case "select":
                    {
                        var selector = element as Selector;
                        if (selector != null)
                        {
                            selector.SelectionChanged += delegate
                            {
                                form.Host.SyncValue(key);
                                Dispatch(form, key, "select");
                            };
                        }
                        break;
                    }
                    case "dblclick":
                    {
                        var control = element as Control;
                        if (control != null)
                        {
                            control.MouseDoubleClick += delegate { Dispatch(form, key, "dblclick"); };
                        }
                        break;
                    }
                    default:
                    {
                        // 新扩展事件（鼠标进出、右键、滚轮、焦点、树/列表列等）
                        // 统一走 FdclFormHost.AttachEvent，避免每个事件在这里再抄一遍。
                        form.Host.AttachEvent(key, eventName,
                            delegate { Dispatch(form, key, eventName); });
                        break;
                    }
                }
                FdclSession.Log("ui-on " + form.Key + " " + key + "#" + eventName + " -> " + handler);
            }
        }

        private static void Dispatch(UiForm form, string key, string eventName)
        {
            string handler;
            if (!form.Handlers.TryGetValue(key + "#" + eventName, out handler)) return;
            if (string.IsNullOrEmpty(handler)) return;
            try
            {
                // 这里十有八九正处在 LISP 执行中（ui-show 里的 init、进程内控件的事件），
                // 绝不能就地 SendStringToExecute：那会把命令文本塞进 LISP 的输入流，
                // 之后 CAD 一直认为 LISP 在跑，所有点击都被挡。统一交给空闲泵。
                FdclIpc.Post(handler, form.Key + "/" + form.Dialog.Name, null);
            }
            catch (Exception ex)
            {
                FdclSession.Log("派发 " + handler + " 失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 按 key 找控件：首次调用为整棵对话框建 key→控件索引，之后 ui-set / ui-get /
        /// ui-value 高频访问都是 O(1)。增删控件时把 form.ControlIndex 置空即可重建。
        /// </summary>
        private static FdclControl FindControl(UiForm form, string key)
        {
            if (form == null || form.Dialog == null || string.IsNullOrEmpty(key)) return null;
            Dictionary<string, FdclControl> index = form.ControlIndex;
            if (index == null)
            {
                index = new Dictionary<string, FdclControl>(StringComparer.OrdinalIgnoreCase);
                IndexControls(form.Dialog, index);
                form.ControlIndex = index;
            }
            FdclControl found;
            return index.TryGetValue(key, out found) ? found : null;
        }

        private static void IndexControls(FdclControl root, Dictionary<string, FdclControl> map)
        {
            if (root == null) return;
            if (!string.IsNullOrEmpty(root.Key) && !map.ContainsKey(root.Key)) map[root.Key] = root;
            foreach (FdclControl child in root.Children) IndexControls(child, map);
        }

        /// <summary>
        /// 读一个嵌套 LISP 列表：(list "a" (list "b" "c") "d") → List&lt;object&gt;{ "a", List{"b","c"}, "d" }。
        /// 返回 null 表示这个位置不是列表。
        /// </summary>
        private static List<object> ReadNode(TypedValue[] all, ref int pos)
        {
            if (all == null || pos < 0 || pos >= all.Length) return null;
            if (all[pos].TypeCode != (short)LispDataType.ListBegin) return null;
            pos++;
            var result = new List<object>();
            while (pos < all.Length)
            {
                short code = all[pos].TypeCode;
                if (code == (short)LispDataType.ListEnd) { pos++; return result; }
                if (code == (short)LispDataType.ListBegin)
                {
                    List<object> nested = ReadNode(all, ref pos);
                    if (nested != null) result.Add(nested);
                    continue;
                }
                object value = all[pos].Value;
                if (value != null) result.Add(value);
                pos++;
            }
            return result;
        }

        /// <summary>把剩余实参按 "name=value" 塞进控件属性；不带 '=' 的忽略。</summary>
        private static void ApplyKeyValueArgs(FdclControl control, ResultBuffer args, int start)
        {
            TypedValue[] all = Lisp.Arr(args);
            for (int i = start; i < all.Length; i++)
            {
                string s = all[i].Value as string;
                if (string.IsNullOrEmpty(s)) continue;
                int eq = s.IndexOf('=');
                if (eq <= 0) continue;
                string name = s.Substring(0, eq).Trim();
                string value = s.Substring(eq + 1).Trim();
                if (name.Length == 0) continue;
                object parsed = value;
                double d;
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) parsed = d;
                control.Set(name, parsed, "Fdcl");
            }
        }

        internal static FdclControlType ParseType(string name)
        {
            string n = (name ?? string.Empty).Trim().ToLowerInvariant();
            switch (n)
            {
                case "button": case "btn": return FdclControlType.Button;
                case "label": case "text": case "paragraph": return FdclControlType.Label;
                case "textbox": case "edit": case "edit_box": return FdclControlType.TextBox;
                case "numeric": case "number": return FdclControlType.NumericBox;
                case "password": return FdclControlType.PasswordBox;
                case "rich": case "richtext": return FdclControlType.RichTextBox;
                case "combo": case "combobox": return FdclControlType.ComboBox;
                case "list": case "listbox": return FdclControlType.ListBox;
                case "checkedlist": return FdclControlType.CheckedListBox;
                case "listview": return FdclControlType.ListView;
                case "tree": case "treeview": return FdclControlType.TreeView;
                case "grid": case "datagrid": case "table": return FdclControlType.DataGrid;
                case "check": case "checkbox": case "toggle": return FdclControlType.CheckBox;
                case "radio": return FdclControlType.RadioButton;
                case "slider": return FdclControlType.Slider;
            case "scrollbar": case "scroll_bar": case "hscrollbar": case "vscrollbar": return FdclControlType.ScrollBar;
                case "progress": return FdclControlType.ProgressBar;
                case "date": return FdclControlType.DatePicker;
                case "image": return FdclControlType.Image;
                case "separator": case "line": return FdclControlType.Separator;
                case "group": case "boxed": return FdclControlType.GroupBox;
                case "tab": return FdclControlType.TabControl;
                case "spacer": return FdclControlType.Spacer;
                case "togglebutton": case "switch": return FdclControlType.ToggleButton;
                case "autocomplete": case "autocompletebox": return FdclControlType.AutoCompleteBox;
                case "link": case "linkbutton": case "hyperlink": return FdclControlType.Hyperlink;
                case "imagebutton": return FdclControlType.ImageButton;
                case "splitbutton": case "split": return FdclControlType.SplitButton;
                case "time": case "timepicker": return FdclControlType.TimePicker;
                case "calendar": case "month": return FdclControlType.Calendar;
                case "rating": case "rate": return FdclControlType.Rating;
                case "color": case "colorpicker": return FdclControlType.ColorPicker;
                case "file": case "filepicker": return FdclControlType.FilePicker;
                case "folder": case "folderpicker": return FdclControlType.FolderPicker;
                case "font": case "fontpicker": return FdclControlType.FontPicker;
                case "statusbar": case "status": return FdclControlType.StatusBar;
                case "badge": return FdclControlType.Badge;
                case "icon": case "imageicon": return FdclControlType.ImageIcon;
                case "card": return FdclControlType.Card;
                case "stepbar": case "steps": return FdclControlType.StepBar;
                case "transfer": return FdclControlType.Transfer;
                case "okonly": return FdclControlType.OkOnly;
                case "okcancel": return FdclControlType.OkCancel;
                case "okcancelhelp": return FdclControlType.OkCancelHelp;
                case "okcancelerror": return FdclControlType.OkCancelError;
                case "expand": case "expander": return FdclControlType.Expander;
                case "scroll": case "scrollviewer": return FdclControlType.ScrollViewer;
                case "canvas": return FdclControlType.Canvas;
                case "tabitem": case "tabpage": return FdclControlType.TabItem;
                case "stackpanel": case "stack": return FdclControlType.StackPanel;
                case "menu": case "menubar": return FdclControlType.Menu;
                case "contextmenu": case "popupmenu": return FdclControlType.ContextMenu;
                case "webbrowser": case "browser": case "web": return FdclControlType.WebBrowser;
                case "badge2": case "corner": return FdclControlType.Badge2;
                case "shield": return FdclControlType.Shield;
                case "notifyicon": case "notify": case "tray": return FdclControlType.NotifyIcon;
                case "propertygrid": case "props": return FdclControlType.PropertyGrid;
                default: return FdclControlType.Label;
            }
        }

        private static bool IsOn(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string t = text.Trim().ToLowerInvariant();
            return t == "1" || t == "t" || t == "true" || t == "yes" || t == "on";
        }
    }
}
