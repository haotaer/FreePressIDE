using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using FreePressIde.Fdcl.AutoCAD;

namespace FreePressIde.Fdcl
{
    // ====================================================================================
    //  C# 门面：让任意 .NET 代码（含 NX / UG 等非 AutoCAD 宿主）直接调用 FDCL 显示界面。
    //  ----------------------------------------------------------------------------------
    //  设计要点：
    //    1. 本文件零 CAD 类型引用（不碰 Autodesk.AutoCAD / ZwSoft.ZwCAD / Gssoft.Gscad），
    //       因此 FreePressIde.Fdcl.dll 可被没有装 AutoCAD 的 .NET 进程加载。
    //    2. 显示前把 FdclFormHost.UseCadOwner / DispatchEvents 置 false，
    //       使 FdclFormHost 不会去取 CAD 主窗口、也不会把事件派发给 LISP——
    //       这两条路径各自隔离在独立方法里，非 CAD 宿主下永不 JIT，不触发 accoremgd 解析。
    //    3. WPF 要求 STA 线程 + 消息循环：当前线程非 STA 时自动起一个 STA 线程显示。
    //       NX / UG 的托管入口线程本身是 STA，可直接调用。
    //
    //  用法：
    //      var r = Fdcl.Dialog("参数输入")
    //          .Add("name", FdclControlType.TextBox, "姓名：")
    //          .Add("count", FdclControlType.TextBox, "数量：", "1")
    //          .AddOkCancel()
    //          .ShowDialog(ownerHwnd);
    //      if (r.Ok) { string name = r.Text("name"); int n = r.Int("count"); }
    // ====================================================================================

    /// <summary>C# 调用 FDCL 的入口门面。</summary>
    public static class Fdcl
    {
        /// <summary>
        /// 新建一个对话框并开始链式构建。
        /// </summary>
        /// <param name="title">窗口标题</param>
        /// <param name="width">窗口宽度（DIP），0 = 自适应</param>
        /// <param name="height">窗口高度（DIP），0 = 自适应</param>
        /// <param name="theme">主题名（如 "classic" / "light" / "dark"），null = 跟随当前</param>
        public static FdclForm Dialog(string title, double width = 0, double height = 0, string theme = null)
        {
            var dialog = new FdclControl(FdclControlType.Dialog) { Name = title ?? "Dialog" };
            if (!string.IsNullOrEmpty(title)) dialog.Set("Title", title);
            if (width > 0) dialog.Set("Width", width);
            if (height > 0) dialog.Set("Height", height);
            if (!string.IsNullOrEmpty(theme)) dialog.Set("Theme", theme);
            return new FdclForm(dialog);
        }

        /// <summary>用一个预先构建好的 FdclControl 对话框模型创建表单（高级用法）。</summary>
        public static FdclForm FromControl(FdclControl dialog)
        {
            if (dialog == null) throw new ArgumentNullException(nameof(dialog));
            return new FdclForm(dialog);
        }

        // -------- 控件工厂（返回 FdclControl，可嵌套进 Row / Col） --------

        /// <summary>创建一个控件节点（不加入表单，用于嵌套布局）。</summary>
        public static FdclControl Control(FdclControlType type, string key = null,
                                          string label = null, object value = null)
        {
            var c = new FdclControl(type) { Key = key ?? string.Empty };
            if (!string.IsNullOrEmpty(label)) c.Set("label", label);
            if (value != null) c.Set("value", value);
            return c;
        }

        /// <summary>横向排列的行容器。</summary>
        public static FdclControl Row(params FdclControl[] children)
        {
            var panel = new FdclControl(FdclControlType.StackPanel);
            panel.Set("orientation", "horizontal");
            if (children != null) foreach (var c in children) if (c != null) panel.AddChild(c);
            return panel;
        }

        /// <summary>纵向排列的列容器。</summary>
        public static FdclControl Col(params FdclControl[] children)
        {
            var panel = new FdclControl(FdclControlType.StackPanel);
            panel.Set("orientation", "vertical");
            if (children != null) foreach (var c in children) if (c != null) panel.AddChild(c);
            return panel;
        }
    }

    /// <summary>对话框构建器：链式加控件、绑事件，最后 Show / ShowDialog。</summary>
    public sealed class FdclForm
    {
        private readonly List<KeyValuePair<string, Action>> _handlers =
            new List<KeyValuePair<string, Action>>();
        private readonly List<KeyValuePair<string, string>> _events =
            new List<KeyValuePair<string, string>>();

        internal FdclForm(FdclControl dialog)
        {
            Dialog = dialog ?? throw new ArgumentNullException(nameof(dialog));
        }

        /// <summary>根对话框模型（高级用户可直接操作）。</summary>
        public FdclControl Dialog { get; private set; }

        /// <summary>外部传入的 Owner 窗口句柄（NX 主窗口等），显示时生效。</summary>
        public IntPtr OwnerHandle { get; set; }

        // -------- 链式构建 --------

        /// <summary>添加一个控件到表单（纵向流式布局）。</summary>
        public FdclForm Add(string key, FdclControlType type, string label = null, object value = null)
        {
            return Add(Fdcl.Control(type, key, label, value));
        }

        /// <summary>添加一个预先构建的控件（可含嵌套子控件）。</summary>
        public FdclForm Add(FdclControl control)
        {
            if (control == null) throw new ArgumentNullException(nameof(control));
            Dialog.AddChild(control);
            return this;
        }

        /// <summary>设置某个控件的属性（property 名同 .fdcl：label / value / list / width …）。</summary>
        public FdclForm Set(string key, string property, object value)
        {
            FdclControl c = Find(key);
            if (c != null) c.Set(property, value);
            return this;
        }

        /// <summary>把控件事件接到 C# 委托。eventName：click / change / select / dblclick / scroll / buttonclick。</summary>
        public FdclForm On(string key, string eventName, Action handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            _events.Add(new KeyValuePair<string, string>(key, eventName ?? string.Empty));
            _handlers.Add(new KeyValuePair<string, Action>(key + "||" + (eventName ?? string.Empty), handler));
            return this;
        }

        /// <summary>表单级快捷键："escape=cancel;ctrl+s=save;mmb=ok"（命中等于点了目标控件）。</summary>
        public FdclForm Shortcuts(string spec)
        {
            if (!string.IsNullOrEmpty(spec)) Dialog.Set("shortcuts", spec);
            return this;
        }

        public FdclForm Title(string title)
        {
            if (!string.IsNullOrEmpty(title)) { Dialog.Name = title; Dialog.Set("Title", title); }
            return this;
        }

        public FdclForm Theme(string theme)
        {
            if (!string.IsNullOrEmpty(theme)) Dialog.Set("Theme", theme);
            return this;
        }

        public FdclForm Resizable(bool resizable)
        {
            Dialog.Set("Resizable", resizable ? "1" : "0");
            return this;
        }

        /// <summary>追加一行「确定 / 取消」按钮，确定关闭为 "ok"，取消为 "cancel"。</summary>
        public FdclForm AddOkCancel(string okText = "确定", string cancelText = "取消")
        {
            var ok = Fdcl.Control(FdclControlType.Button, "ok", okText);
            var cancel = Fdcl.Control(FdclControlType.Button, "cancel", cancelText);
            Add(Fdcl.Row(ok, cancel));
            On("ok", "click", () => Close("ok"));
            On("cancel", "click", () => Close("cancel"));
            return this;
        }

        // -------- 显示 --------

        private FdclFormHost _host;

        /// <summary>以编程方式关闭表单并设定关闭原因（供按钮回调调用）。</summary>
        public void Close(string reason)
        {
            if (_host != null && _host.IsAlive) _host.Close(reason);
        }

        /// <summary>模态显示，阻塞到用户关闭，返回各控件值与关闭原因。</summary>
        public FdclResult ShowDialog(IntPtr owner = default)
        {
            IntPtr ownerToUse = owner != IntPtr.Zero ? owner : OwnerHandle;
            return RunOnSta(() => ShowDialogCore(ownerToUse));
        }

        /// <summary>
        /// 非模态显示，立即返回；关闭时回调 onClose（可为 null）。
        /// 必须在 STA 线程上调用（NX / UG 主线程本身就是 STA）；非 STA 请改用 ShowDialog，
        /// 或自行起 STA 线程 + Dispatcher.Run 后调用本方法。
        /// </summary>
        public void Show(IntPtr owner = default, Action<FdclResult> onClose = null)
        {
            if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
                throw new FdclException("非模态 Show 必须在 STA 线程上调用（NX 主线程为 STA）；非 STA 请用 ShowDialog。");
            IntPtr ownerToUse = owner != IntPtr.Zero ? owner : OwnerHandle;
            ShowCore(ownerToUse, onClose);
        }

        // -------- 内部 --------

        private FdclControl Find(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            return FindRecursive(Dialog, key);
        }

        private static FdclControl FindRecursive(FdclControl parent, string key)
        {
            if (parent == null) return null;
            if (string.Equals(parent.Key, key, StringComparison.OrdinalIgnoreCase)) return parent;
            foreach (var c in parent.Children)
            {
                var found = FindRecursive(c, key);
                if (found != null) return found;
            }
            return null;
        }

        private static void EnsureWpfApplication()
        {
            if (Application.Current == null)
            {
                // 宿主（NX / 控制台）没有 WPF Application 时创建一个，
                // 但不 Run——ShowDialog 自己会泵消息。OnExplicitShutdown 防止一关窗就退出。
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            }
        }

        private FdclResult ShowDialogCore(IntPtr owner)
        {
            bool prevOwner = FdclFormHost.UseCadOwner;
            bool prevDispatch = FdclFormHost.DispatchEvents;
            FdclFormHost.UseCadOwner = false;
            FdclFormHost.DispatchEvents = false;
            try
            {
                EnsureWpfApplication();
                string error;
                _host = FdclFormHost.BuildCore("cs", "fdcl", Dialog, owner, out error);
                if (_host == null)
                    return new FdclResult { Reason = "error", Error = error };

                AttachHandlers(_host);
                _host.Window.ShowDialog();

                return CollectResult(_host);
            }
            finally
            {
                _host = null;
                FdclFormHost.UseCadOwner = prevOwner;
                FdclFormHost.DispatchEvents = prevDispatch;
            }
        }

        private void ShowCore(IntPtr owner, Action<FdclResult> onClose)
        {
            bool prevOwner = FdclFormHost.UseCadOwner;
            bool prevDispatch = FdclFormHost.DispatchEvents;
            FdclFormHost.UseCadOwner = false;
            FdclFormHost.DispatchEvents = false;
            try
            {
                EnsureWpfApplication();
                string error;
                _host = FdclFormHost.BuildCore("cs", "fdcl", Dialog, owner, out error);
                if (_host == null)
                {
                    onClose?.Invoke(new FdclResult { Reason = "error", Error = error });
                    return;
                }
                AttachHandlers(_host);
                if (onClose != null)
                {
                    _host.Window.Closed += delegate
                    {
                        FdclFormHost snapshot = _host;
                        onClose(CollectResult(snapshot));
                    };
                }
                _host.Window.Show();
            }
            finally
            {
                FdclFormHost.UseCadOwner = prevOwner;
                FdclFormHost.DispatchEvents = prevDispatch;
            }
        }

        private void AttachHandlers(FdclFormHost host)
        {
            for (int i = 0; i < _events.Count; i++)
            {
                var ev = _events[i];
                var h = _handlers[i];
                host.AttachEvent(ev.Key, ev.Value, h.Value);
            }
        }

        private static FdclResult CollectResult(FdclFormHost host)
        {
            var result = new FdclResult { Reason = host != null ? (host.CloseReason ?? "close") : "close" };
            if (host != null)
            {
                foreach (string key in host.Tiles.Keys)
                {
                    try { host.SyncValue(key); } catch { }
                    object v;
                    if (host.Values.TryGetValue(key, out v)) result.Values[key] = v;
                }
            }
            return result;
        }

        /// <summary>WPF 窗口必须在 STA 线程上创建；当前线程非 STA 时切到新 STA 线程执行。</summary>
        private static T RunOnSta<T>(Func<T> work)
        {
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
                return work();

            T result = default(T);
            Exception error = null;
            var t = new Thread(() =>
            {
                try { result = work(); }
                catch (Exception ex) { error = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (error != null) throw new FdclException("FDCL 显示失败：" + error.Message, error);
            return result;
        }
    }

    /// <summary>对话框返回值：关闭原因 + 各控件（按 Key）的最终值。</summary>
    public sealed class FdclResult
    {
        /// <summary>关闭原因："ok" / "cancel" / "close" / "error" 等。</summary>
        public string Reason { get; set; }

        /// <summary>构建/显示失败时的错误信息（Reason == "error" 时有效）。</summary>
        public string Error { get; set; }

        /// <summary>是否以 "ok" 关闭。</summary>
        public bool Ok => string.Equals(Reason, "ok", StringComparison.OrdinalIgnoreCase);

        /// <summary>各控件 Key → 最终值。</summary>
        public Dictionary<string, object> Values { get; } =
            new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        public object this[string key]
        {
            get { object v; return Values.TryGetValue(key, out v) ? v : null; }
        }

        public string Text(string key)
        {
            object v = this[key];
            return v == null ? string.Empty : Convert.ToString(v);
        }

        public int Int(string key, int fallback = 0)
        {
            object v = this[key];
            if (v is int i) return i;
            int parsed;
            return int.TryParse(Text(key), out parsed) ? parsed : fallback;
        }

        public double Double(string key, double fallback = 0)
        {
            object v = this[key];
            if (v is double d) return d;
            double parsed;
            return double.TryParse(Text(key), out parsed) ? parsed : fallback;
        }

        public bool Bool(string key)
        {
            object v = this[key];
            if (v is bool b) return b;
            int i;
            if (int.TryParse(Text(key), out i)) return i != 0;
            string s = Text(key).Trim().ToUpperInvariant();
            return s == "T" || s == "TRUE" || s == "YES" || s == "1";
        }
    }

    /// <summary>FDCL C# 门面抛出的异常。</summary>
    public sealed class FdclException : Exception
    {
        public FdclException(string message) : base(message) { }
        public FdclException(string message, Exception inner) : base(message, inner) { }
    }
}
