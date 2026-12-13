using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using FreePressIde.Fdcl;
using FreePressIde.Fdcl.AutoCAD;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// 纯 C# / .NET 门面：不写 LISP、不依赖 AutoCAD，用声明式代码直接驱动
    /// FDCL 的 60+ 控件构建引擎 + 主题 + 键位 + 布局。
    /// <code>
    /// var f = Fdcl.Dialog("登录", 360, 200, "dark")
    ///     .Add(FdclControlType.Label,   "l1", 20, 20, 80, 24, "用户名")
    ///     .Add(FdclControlType.TextBox, "user", 110, 20, 220, 24)
    ///     .Add(FdclControlType.Button,  "ok", 230, 140, 90, 28, "确定")
    ///     .Shortcuts("escape=cancel;enter=ok");
    /// var r = f.ShowDialog();
    /// if (r.Reason == "ok") Console.WriteLine(r["user"]);
    /// </code>
    /// 要点：引用本程序集（FreePressIde.Fdcl.dll）即可，WPF 主题 / 布局 / 控件
    /// 全部由运行时负责，界面代码量可比手写 XAML + code-behind 下降一个数量级。
    /// </summary>
    public static class Fdcl
    {
        /// <summary>创建一张对话框（声明式构建器）。</summary>
        public static FdclForm Dialog(string title, double width = 480, double height = 320, string theme = null)
        {
            var dlg = new FdclControl(FdclControlType.Dialog) { Key = "dlg", Name = title ?? "Dialog" };
            dlg.Set("Title", title ?? "Dialog");
            if (width > 0) dlg.Set("Width", width);
            if (height > 0) dlg.Set("Height", height);
            if (!string.IsNullOrEmpty(theme)) dlg.Set("Theme", theme);
            return new FdclForm(dlg);
        }

        /// <summary>运行期切换全局主题（light / dark / blue / ...），后续新窗口生效。</summary>
        public static bool SetTheme(string theme)
        {
            try
            {
                FdclTheme parsed = FdclTheme.Parse(theme);
                FdclTheme.Current = parsed;
                return true;
            }
            catch { return false; }
        }

        /// <summary>最小输入框：标题 + 提示 + 默认值，确定返回文本，取消返回 null。</summary>
        public static string Input(string title, string label, string defaultValue = null)
        {
            var f = Dialog(title, 380, 150)
                .Add(FdclControlType.Label, "l1", 20, 20, 340, 24, label ?? "")
                .Add(FdclControlType.TextBox, "val", 20, 52, 340, 26)
                .Add(FdclControlType.Button, "ok", 250, 96, 110, 28, "确定")
                .Set("val", "Value", defaultValue ?? "")
                .Shortcuts("escape=cancel;enter=ok");
            var r = f.ShowDialog();
            return r.Reason == "ok" ? r["val"] : null;
        }
    }

    /// <summary>声明式表单构建器：链式 Add / Set / On，最后 ShowDialog 或 Show。</summary>
    public sealed class FdclForm
    {
        internal readonly FdclControl Dialog;
        private readonly Dictionary<string, Action> _handlers = new Dictionary<string, Action>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> CloseButtons = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "ok", "cancel", "close", "yes", "no", "abort", "retry", "ignore" };
        private FdclFormHost _host;

        /// <summary>宿主主窗口句柄（NX / 其它非 CAD 宿主用；0 表示不设 Owner）。</summary>
        public IntPtr OwnerHandle;

        internal FdclForm(FdclControl dialog) { Dialog = dialog; }

        /// <summary>添加控件。props 为 "name=value" 形式的运行期属性（如 "theme=dark"）。</summary>
        public FdclForm Add(FdclControlType type, string key, double x, double y, double w, double h,
                            string label = null, params string[] props)
        {
            var c = new FdclControl(type) { Key = key, Name = key };
            c.Set("Left", x); c.Set("Top", y); c.Set("Width", w); c.Set("Height", h);
            if (!string.IsNullOrEmpty(label)) c.Set("Label", label);
            if (props != null)
                foreach (string p in props) ApplyKv(c, p);
            Dialog.AddChild(c);
            return this;
        }

        /// <summary>显示前/运行期设置控件属性。</summary>
        public FdclForm Set(string key, string name, object value)
        {
            FdclControl c = Find(Dialog, key);
            if (c != null) c.Set(name, value);
            if (_host != null && _host.IsAlive)
            {
                try
                {
                    string n = (name ?? string.Empty).ToLowerInvariant();
                    string text = value == null ? string.Empty : Convert.ToString(value, CultureInfo.InvariantCulture);
                    switch (n)
                    {
                        case "value":
                        case "text":
                            _host.WriteValue(key, text); break;
                        case "enabled":
                            _host.SetEnabled(key, FdclFormHost.IsOn(text)); break;
                        case "visible":
                            _host.SetVisible(key, FdclFormHost.IsOn(text)); break;
                        case "focus":
                            _host.SetFocus(key); break;
                        case "backcolor":
                        case "background":
                            _host.SetBackColor(key, text); break;
                        default:
                            // 其它属性仅更新模型（已显示控件不重建），不抛错
                            break;
                    }
                }
                catch { }
            }
            return this;
        }

        /// <summary>挂事件：eventName 为 click / changed / selected / ...（缺省 click）。</summary>
        public FdclForm On(string key, string eventName, Action handler)
        {
            if (handler != null)
                _handlers[key + "#" + (string.IsNullOrEmpty(eventName) ? "click" : eventName.ToLowerInvariant())] = handler;
            return this;
        }

        /// <summary>表单级键位表，如 "escape=cancel;ctrl+s=save;f5=refresh"。</summary>
        public FdclForm Shortcuts(string spec)
        {
            if (!string.IsNullOrEmpty(spec)) Dialog.Set("shortcuts", spec);
            return this;
        }

        /// <summary>读取控件当前值（文本 / 选中索引 / 1|0）。</summary>
        public string Get(string key)
        {
            if (_host != null)
            {
                try
                {
                    _host.SyncValue(key);
                    object v = _host.ReadValue(key);
                    return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
                }
                catch { }
            }
            return null;
        }

        /// <summary>模态显示，关闭后返回各控件值与关闭原因（ok / cancel / ...）。</summary>
        public FdclResult ShowDialog()
        {
            Build();
            Wire();
            try { _host.Window.ShowDialog(); }
            catch (Exception ex) { throw new InvalidOperationException("FDCL 显示失败：" + ex.Message, ex); }
            return CollectResult();
        }

        /// <summary>非模态显示。</summary>
        public void Show()
        {
            Build();
            Wire();
            _host.Window.Show();
        }

        public void Close(string reason = "close")
        {
            if (_host != null) _host.Close(reason);
        }

        /// <summary>底层 WPF 窗口，供需要原生窗口操作的场景使用。</summary>
        public Window Window => _host?.Window;

        // ---------------- 内部 ----------------

        private void Build()
        {
            EnsureApplication();
            // 纯 .NET 宿主：不取 CAD 主窗口作 owner，避免加载 AutoCAD 互操作程序集
            bool oldUseCad = FdclFormHost.UseCadOwner;
            FdclFormHost.UseCadOwner = false;
            try
            {
                string error;
                _host = FdclFormHost.BuildCore(null, "fdcl", Dialog, OwnerHandle, out error);
                if (_host == null)
                    throw new InvalidOperationException("FDCL 构建失败：" + (error ?? "未知错误"));
            }
            finally { FdclFormHost.UseCadOwner = oldUseCad; }
        }

        private void Wire()
        {
            if (_host == null) return;
            foreach (var kv in _handlers)
            {
                int hash = kv.Key.IndexOf('#');
                if (hash < 0) continue;
                string key = kv.Key.Substring(0, hash);
                string evt = kv.Key.Substring(hash + 1);
                _host.AttachEvent(key, evt, kv.Value);
            }
            // 自动把 ok/cancel/... 按钮的点击映射为关闭（没有显式 On 时），减少样板
            foreach (string key in new List<string>(_host.Tiles.Keys))
            {
                if (!CloseButtons.Contains(key)) continue;
                if (_handlers.ContainsKey(key + "#click")) continue;
                string reason = key;
                _host.AttachEvent(key, "click", () => _host.Close(reason));
            }
        }

        private FdclResult CollectResult()
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (_host != null)
            {
                foreach (string key in new List<string>(_host.Tiles.Keys))
                {
                    try
                    {
                        _host.SyncValue(key);
                        object v = _host.ReadValue(key);
                        values[key] = v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
                    }
                    catch { values[key] = null; }
                }
            }
            return new FdclResult(_host?.CloseReason, values);
        }

        private static void EnsureApplication()
        {
            if (Application.Current == null)
                new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        }

        internal static FdclControl Find(FdclControl root, string key)
        {
            if (root == null) return null;
            if (string.Equals(root.Key, key, StringComparison.OrdinalIgnoreCase)) return root;
            foreach (FdclControl c in root.Children)
            {
                FdclControl f = Find(c, key);
                if (f != null) return f;
            }
            return null;
        }

        private static void ApplyKv(FdclControl c, string kv)
        {
            if (string.IsNullOrEmpty(kv)) return;
            int eq = kv.IndexOf('=');
            if (eq <= 0) return;
            c.Set(kv.Substring(0, eq).Trim(), kv.Substring(eq + 1));
        }
    }

    /// <summary>ShowDialog 的返回：关闭原因 + 各控件值。</summary>
    public sealed class FdclResult
    {
        public string Reason { get; }
        public IReadOnlyDictionary<string, string> Values { get; }
        internal FdclResult(string reason, Dictionary<string, string> values)
        {
            Reason = reason;
            Values = values;
        }
        public string this[string key] =>
            Values != null && Values.TryGetValue(key, out string v) ? v : null;
    }
}
