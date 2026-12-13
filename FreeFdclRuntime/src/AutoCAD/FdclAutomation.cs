using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using FreePressIde.Fdcl;
// CAD 平台命名空间（Autodesk.AutoCAD / ZwSoft.ZwCAD / Gssoft.Gscad）由 PlatformUsings.cs 统一映射，
// 这里 ResultBuffer / TypedValue / LispDataType / LispFunctionAttribute 都走别名，三端共用一份源码。

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// FDCL 的 COM 自动化门面：让 VBA / VBScript / Python(pywin32) / C++ 等任意 COM 语言
    /// 直接调用正在 CAD 进程里运行的 FDCL。
    ///
    /// 获取实例（零配置，三端通用）：
    ///     Dim api As Object
    ///     Set api = GetObject(, "FreePressIde.Fdcl")
    ///
    /// 典型用法（VBA）：
    ///     api.SetTheme "dark"
    ///     Dim f As Object: Set f = api.Dialog("登录", 360, 200, "dark")
    ///     f.Add "label", "l1", 20, 20, 80, 24, "用户名"
    ///     f.Add "textbox", "user", 110, 20, 220, 24
    ///     f.Add "button", "ok", 230, 140, 90, 28, "确定"
    ///     f.Shortcuts "escape=cancel;enter=ok"
    ///     Dim r As Object: Set r = f.Show
    ///     If r.Reason = "ok" Then MsgBox r.Value("user")
    ///
    /// 也能调用全部 fdcl:/dcl: LISP 函数（530+ 个，反射直连 .NET 实现）：
    ///     api.Eval "fdcl:ui-theme", Array("dark")
    ///     api.Eval "fdcl:form-show", Array("MyProj/MainForm")
    /// </summary>
    [ComVisible(true)]
    [Guid("6F3A1C20-7E4B-4A5D-9C1E-2B8A0D4F6E11")]
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    public sealed class FdclAutomation
    {
        private const string RotName = "FreePressIde.Fdcl";
        private static FdclAutomation _instance;

        public FdclAutomation() { }

        // ---------------- 元信息 ----------------

        public string Version
        {
            get
            {
                try { return typeof(FdclAutomation).Assembly.GetName().Version.ToString(); }
                catch { return "?"; }
            }
        }

        /// <summary>当前宿主 CAD 平台，由编译期 CAD_* 常量决定，三端各自正确。</summary>
        public string Platform
        {
            get
            {
#if CAD_ZWCAD
                return "ZWCAD";
#elif CAD_GSTARCAD
                return "GstarCAD";
#else
                return "AutoCAD";
#endif
            }
        }

        public int FormCount
        {
            get { try { return FdclSession.OpenForms.Count; } catch { return 0; } }
        }

        public int FunctionCount
        {
            get { EnsureCache(); return _functions.Count; }
        }

        public bool ComRegistered => FdclComRot.IsRegistered;
        public string ComName => FdclComRot.DisplayName;

        // ---------------- 主题 / 通用 ----------------

        public bool SetTheme(string name)
        {
            try { return Fdcl.SetTheme(name); } catch (Exception ex) { return Fail(ex); }
        }

        /// <summary>最小输入框：返回输入文本；取消返回空串。</summary>
        public string Input(string title, string label, string defaultValue)
        {
            try { return Fdcl.Input(title, label, defaultValue) ?? string.Empty; }
            catch (Exception ex) { return "ERR:" + ex.Message; }
        }

        // 状态文本走 CAD 无关实现：进程里没有 AutoCAD 时也能返回完整信息，而不是抛 FileNotFound。
        public string Info()
        {
            try { return FdclInfoText.Build(null); }
            catch (Exception ex) { return "ERR:" + ex.Message; }
        }

        public void CloseAll()
        {
            try { FdclSession.CloseAll(); } catch { }
        }

        // ---------------- 动态 UI（C# 门面的 COM 包装） ----------------

        /// <summary>创建一张对话框构建器（不显示）。width/height 传 0 用默认 480x320，可省略。</summary>
        public object Dialog(string title, double width = 0, double height = 0, string theme = null)
        {
            try
            {
                return new FdclComForm(Fdcl.Dialog(title, width, height, theme));
            }
            catch (Exception ex) { return "ERR:" + ex.Message; }
        }

        // ---------------- 已加载项目表单 ----------------

        public string ShowForm(string formKey)
        {
            try
            {
                string error;
                FdclFormHost host = FdclSession.ShowForm(formKey, out error);
                return host != null ? "ok" : ("err:" + (error ?? "unknown"));
            }
            catch (Exception ex) { return "err:" + ex.Message; }
        }

        public bool CloseForm(string formKey)
        {
            try
            {
                FdclFormHost host = FdclSession.FindForm(formKey);
                if (host == null) return false;
                host.Close("com");
                return true;
            }
            catch { return false; }
        }

        public bool IsFormOpen(string formKey)
        {
            try { return FdclSession.FindForm(formKey)?.IsAlive == true; }
            catch { return false; }
        }

        // ---------------- LISP 全量函数反射调用 ----------------

        /// <summary>
        /// 调用任意已注册的 fdcl:/dcl: 函数。args 可以是：
        ///   - 不传 / null：无参
        ///   - VBA Array(...) 或任意数组 / IList：按元素依次传参
        ///   - 单个标量：作为唯一参数
        /// 返回值被序列化成字符串：nil→""，T→"T"，列表→"(a b c)"。出错返回 "ERR:..."。
        /// 例：api.Eval("fdcl:ui-theme", Array("dark"))
        ///     api.Eval("fdcl:form-show", Array("MyProj/MainForm"))
        /// </summary>
        public string Eval(string name, object args = null)
        {
            try
            {
                EnsureCache();
                MethodInfo method;
                if (!_functions.TryGetValue(name ?? string.Empty, out method))
                    return "ERR:unknown-function:" + name;

                var values = new List<TypedValue>();
                if (args != null)
                {
                    if (args is Array arr)
                        foreach (object e in arr) values.Add(ToTv(e));
                    else if (args is System.Collections.IList list)
                        foreach (object e in list) values.Add(ToTv(e));
                    else
                        values.Add(ToTv(args));
                }

                ResultBuffer rb = values.Count > 0 ? new ResultBuffer(values.ToArray()) : null;
                object ret;
                try { ret = method.Invoke(null, new object[] { rb }); }
                catch (TargetInvocationException tie) { return "ERR:" + (tie.InnerException?.Message ?? tie.Message); }

                return Stringify(ret as ResultBuffer);
            }
            catch (Exception ex) { return "ERR:" + ex.Message; }
        }

        /// <summary>所有已注册 fdcl:/dcl: 函数名（用于从外部语言发现可用能力）。</summary>
        public string[] FunctionNames()
        {
            EnsureCache();
            return _functionNames.ToArray();
        }

        // ---------------- 实例化 / 注册 ----------------

        /// <summary>Initialize 调用：创建单例并注册进 ROT；失败只记日志，不影响 CAD。</summary>
        internal static bool Start()
        {
            try
            {
                if (_instance == null) _instance = new FdclAutomation();
                bool ok = FdclComRot.Register(RotName, _instance);
                FdclSession.Log("COM 自动化注册 ROT[" + RotName + "]：" + (ok ? "ok" : "fail"));
                return ok;
            }
            catch (Exception ex)
            {
                FdclSession.Log("COM 自动化启动异常：" + ex.Message);
                return false;
            }
        }

        internal static void Stop()
        {
            try { FdclComRot.Revoke(); } catch { }
        }

        // ---------------- 内部：反射缓存 ----------------

        private static Dictionary<string, MethodInfo> _functions;
        private static List<string> _functionNames;
        private static readonly object CacheGate = new object();

        private static void EnsureCache()
        {
            if (_functions != null) return;
            lock (CacheGate)
            {
                if (_functions != null) return;
                _functions = new Dictionary<string, MethodInfo>(StringComparer.OrdinalIgnoreCase);
                _functionNames = new List<string>();
                try
                {
                    foreach (Type type in typeof(FdclAutomation).Assembly.GetTypes())
                    {
                        MethodInfo[] methods;
                        try { methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static); }
                        catch { continue; }
                        foreach (MethodInfo method in methods)
                        {
                            foreach (object attr in method.GetCustomAttributes(typeof(LispFunctionAttribute), false))
                            {
                                var lisp = attr as LispFunctionAttribute;
                                if (lisp == null) continue;
                                string global = lisp.GlobalName ?? method.Name;
                                if (string.IsNullOrEmpty(global)) continue;
                                if (!_functions.ContainsKey(global))
                                {
                                    _functions.Add(global, method);
                                    _functionNames.Add(global);
                                }
                            }
                        }
                    }
                }
                catch (ReflectionTypeLoadException) { /* 部分类型加载失败不致命，已收集到的仍可用 */ }
                _functionNames.Sort(StringComparer.OrdinalIgnoreCase);
            }
        }

        private static TypedValue ToTv(object v)
        {
            if (v == null) return new TypedValue((int)LispDataType.Nil);
            if (v is bool b)
                return b ? new TypedValue((int)LispDataType.T_atom) : new TypedValue((int)LispDataType.Nil);
            Type t = v.GetType();
            if (t == typeof(int) || t == typeof(short) || t == typeof(long) || t == typeof(byte) || t == typeof(sbyte)
                || t == typeof(uint) || t == typeof(ushort) || t == typeof(ulong))
                return new TypedValue((int)LispDataType.Int32, Convert.ToInt32(v, CultureInfo.InvariantCulture));
            if (t == typeof(double) || t == typeof(float) || t == typeof(decimal))
                return new TypedValue((int)LispDataType.Double, Convert.ToDouble(v, CultureInfo.InvariantCulture));
            return new TypedValue((int)LispDataType.Text,
                Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty);
        }

        private static string Stringify(ResultBuffer rb)
        {
            if (rb == null) return string.Empty;
            var sb = new StringBuilder();
            bool first = true;
            try
            {
                foreach (TypedValue tv in rb.AsArray())
                {
                    short code = tv.TypeCode;
                    if (code == (short)LispDataType.ListBegin)
                    {
                        if (!first) sb.Append(' ');
                        sb.Append('(');
                        first = false;
                        continue;
                    }
                    if (code == (short)LispDataType.ListEnd) { sb.Append(')'); continue; }
                    if (!first) sb.Append(' ');
                    sb.Append(Lisp.Text(tv) ?? string.Empty);
                    first = false;
                }
            }
            catch { }
            return sb.ToString();
        }

        private static bool Fail(Exception ex)
        {
            try { FdclSession.Log("COM 调用失败：" + ex.Message); } catch { }
            return false;
        }
    }

    /// <summary>
    /// 对话框构建器的 COM 包装。用字符串控件类型（"button"/"textbox"/...）替代枚举，
    /// 对 VBA 等弱类型语言更友好；内部直接转调 FdclForm。
    /// </summary>
    [ComVisible(true)]
    [Guid("6F3A1C20-7E4B-4A5D-9C1E-2B8A0D4F6E12")]
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    public sealed class FdclComForm
    {
        private FdclForm _inner;

        public FdclComForm() { }
        internal FdclComForm(FdclForm inner) { _inner = inner; }

        /// <summary>添加控件。type 取 "button"/"label"/"textbox"/"combobox"/"listbox"/
        /// "checkbox"/"image"/"listview"/"treeview"/"grid"/"slider"/...（与 fdcl:ui-add 同名）。
        /// 成功返回 true；类型名无法识别返回 false。</summary>
        public bool Add(string type, string key, double x, double y, double w, double h, string label)
        {
            if (_inner == null) return false;
            try
            {
                FdclControlType ct;
                try { ct = (FdclControlType)Enum.Parse(typeof(FdclControlType), type ?? string.Empty, true); }
                catch { return false; }
                _inner.Add(ct, key, x, y, w, h, label);
                return true;
            }
            catch { return false; }
        }

        public void Set(string key, string name, object value)
        {
            if (_inner == null) return;
            try { _inner.Set(key, name, value); } catch { }
        }

        public void Shortcuts(string spec)
        {
            if (_inner == null) return;
            try { _inner.Shortcuts(spec); } catch { }
        }

        /// <summary>模态显示，返回 FdclComResult（Reason + 值）。</summary>
        public object Show()
        {
            if (_inner == null) return null;
            try { return new FdclComResult(_inner.ShowDialog()); }
            catch (Exception ex) { return "ERR:" + ex.Message; }
        }

        /// <summary>非模态显示。</summary>
        public void ShowModeless()
        {
            if (_inner == null) return;
            try { _inner.Show(); } catch { }
        }

        public string Get(string key)
        {
            if (_inner == null) return null;
            try { return _inner.Get(key); } catch { return null; }
        }

        public void Close(string reason)
        {
            if (_inner == null) return;
            try { _inner.Close(string.IsNullOrEmpty(reason) ? "close" : reason); } catch { }
        }
    }

    /// <summary>Show() 的返回：关闭原因 + 各控件值。</summary>
    [ComVisible(true)]
    [Guid("6F3A1C20-7E4B-4A5D-9C1E-2B8A0D4F6E13")]
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    public sealed class FdclComResult
    {
        private FdclResult _inner;

        public FdclComResult() { }
        internal FdclComResult(FdclResult inner) { _inner = inner; }

        public string Reason => _inner?.Reason ?? string.Empty;

        public string Value(string key)
        {
            try { return _inner?[key] ?? string.Empty; } catch { return string.Empty; }
        }

        public string[] Keys()
        {
            if (_inner?.Values == null) return new string[0];
            var list = new List<string>();
            foreach (string k in _inner.Values.Keys) list.Add(k);
            return list.ToArray();
        }
    }
}
