using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
// 平台命名空间（Autodesk.AutoCAD / ZwSoft.ZwCAD / Gssoft.Gscad）由 PlatformUsings.cs 统一映射。

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// 实参校验结论 —— 六种判定结果，和提示文案一一对应。
    /// </summary>
    internal enum ArgFault
    {
        /// <summary>该有实参却没有</summary>
        Missing,
        /// <summary>实参比函数声明的多</summary>
        TooMany,
        /// <summary>类型对不上</summary>
        WrongType,
        /// <summary>该位置不接受 NIL</summary>
        Nil,
        /// <summary>类型对但取值不合法（越界、带小数等）</summary>
        Invalid,
        /// <summary>路径指向的表单/控件不存在</summary>
        NoObject
    }

    /// <summary>
    /// 错误提示层 —— 本项目自有的两条用户可见提示（参数异常、项目加载失败）。
    ///
    /// 设计约定：
    ///   · 标题固定为产品名 "FDCL 运行时错误"，不借用任何第三方运行时名称；
    ///   · 正文按「错误 / 函数 / 参数」三项组织，便于用户按提示定位到具体实参；
    ///   · 参数错误名用六类固定说法（不允许NIL值 / 参数太少 / 参数类型错误 /
    ///     参数太多 / 参数无效 / 没有对象实例），与各函数的参数表一一对得上。
    ///
    /// 另有「抑制消息」开关（dcl-SuppressMessages / dcl-HideErrorMsgBox / dcl-ShowErrorMsgBox），
    /// 抑制后既不弹窗也不打命令行。
    /// </summary>
    internal static class OdclError
    {
        /// <summary>dcl-SuppressMessages 状态。</summary>
        internal static bool MessagesSuppressed;

        /// <summary>提示语言：0=中文 1=英文，按系统 UI 语言判定。</summary>
        internal static int Language = DetectLanguage();

        private static int DetectLanguage()
        {
            try
            {
                string lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                return string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            }
            catch
            {
                return 0;
            }
        }

        private const uint MB_OK = 0x00000000;
        private const uint MB_ICONERROR = 0x00000010;
        private const uint MB_ICONWARNING = 0x00000030;
        private const uint MB_TOPMOST = 0x00040000;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
        private static extern int MessageBoxNative(IntPtr hWnd, string text, string caption, uint type);

        internal static string Title
        {
            get { return Language == 1 ? "FDCL Runtime Error" : "FDCL 运行时错误"; }
        }

        internal static string KindName(ArgFault kind)
        {
            switch (kind)
            {
                case ArgFault.Nil: return Language == 1 ? "NIL value not allowed" : "不允许NIL值";
                case ArgFault.Missing: return Language == 1 ? "Expected more arguments" : "参数太少";
                case ArgFault.WrongType: return Language == 1 ? "Invalid argument type" : "参数类型错误";
                case ArgFault.TooMany: return Language == 1 ? "Too many arguments" : "参数太多";
                case ArgFault.Invalid: return Language == 1 ? "Invalid argument" : "参数无效";
                case ArgFault.NoObject: return Language == 1 ? "No object instance" : "没有对象实例";
            }
            return string.Empty;
        }

        /// <summary>构造参数异常文本。</summary>
        internal static string BuildArgumentText(string functionName, int argIndex, ArgFault kind, string additional = null)
        {
            string body = Language == 1
                ? "An FDCL function argument processing exception has occurred!\r\n\r\nError: {0}\r\nFunction: {1}\r\nArgument: {2}"
                : "FDCL 参数处理异常！\r\n\r\n错误: {0}\r\n函数: {1}\r\n参数: {2}";
            string text = string.Format(CultureInfo.InvariantCulture, body,
                KindName(kind), functionName ?? string.Empty, argIndex.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(additional))
            {
                text += "\r\n\r\n" + additional;
            }
            return text;
        }

        /// <summary>
        /// 报参数错误：默认只写日志 + 命令行，不再弹模态框。
        /// 模态框会卡在 CAD 主线程上（看起来像 CAD 死了），排查阶段可用
        /// 环境变量 FDCL_ARG_BOX=1 把弹窗打开。
        /// </summary>
        internal static void ReportArgument(string functionName, int argIndex, ArgFault kind, string additional = null)
        {
            FdclSession.Log("arg-error " + functionName + " #" + argIndex + " " + KindName(kind)
                            + (string.IsNullOrEmpty(additional) ? "" : " " + additional));
            if (MessagesSuppressed)
            {
                return;
            }

            string text = BuildArgumentText(functionName, (argIndex < 0 ? 0 : argIndex), kind, additional);
            // 命令行留痕：用户看得见、也不会挡住 CAD
            try { Lisp.Write("; " + text.Replace("\r\n", " ")); } catch { }

            if (Environment.GetEnvironmentVariable("FDCL_ARG_BOX") == "1")
            {
                ShowBox(text, MB_ICONERROR);
            }
        }

        /// <summary>项目加载失败等需要独立弹窗的场合。</summary>
        internal static void Alert(string message)
        {
            if (MessagesSuppressed)
            {
                return;
            }
            ShowBox(message, MB_ICONERROR);
        }

        internal static void ReportProjectLoadFailure(string path)
        {
            FdclSession.Log("project-load 失败 " + path);
            string text = Language == 1
                ? "Project failed to load!\r\nThe file could not be found or an error occurred while reading the file.\r\n\r\n[" + (path ?? string.Empty) + "]"
                : "项目加载失败!\r\n文件未找到 或读取时发生错误.\r\n\r\n[" + (path ?? string.Empty) + "]";
            Alert(text);
        }

        private static void ShowBox(string text, uint icon)
        {
            IntPtr owner = MainWindowHandle();
            try
            {
                MessageBoxNative(owner, text, Title, MB_OK | icon | MB_TOPMOST);
            }
            catch (Exception ex)
            {
                FdclSession.Log("弹窗失败：" + ex.Message + " / " + text.Replace("\r\n", " "));
                Lisp.Write("; error: " + text.Replace("\r\n", " "));
            }
        }

        /// <summary>
        /// 取 AutoCAD 主窗口句柄（弹窗时作为 owner）。
        /// 三家 CAD 的 Application.MainWindow 类型不同（甚至可能没有），走反射取 Handle，
        /// 取不到就退回进程主窗口，绝不因为找不到 owner 就吞掉错误。
        /// </summary>
        internal static IntPtr MainWindowHandle()
        {
            try
            {
                var appType = typeof(AcApp);
                var mainWindowProp = appType.GetProperty("MainWindow");
                object mw = mainWindowProp == null ? null : mainWindowProp.GetValue(null, null);
                if (mw != null)
                {
                    var handleProp = mw.GetType().GetProperty("Handle");
                    if (handleProp != null)
                    {
                        object h = handleProp.GetValue(mw, null);
                        if (h is IntPtr) return (IntPtr)h;
                        if (h is long) return new IntPtr((long)h);
                    }
                }
            }
            catch
            {
            }
            try
            {
                return System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
            }
            catch
            {
                return IntPtr.Zero;
            }
        }
    }

    /// <summary>
    /// 实参读取器 —— 按「槽位」逐个消费 LISP 传来的实参。
    ///
    /// 工作方式：调用方声明这一格要什么（文本 / 整数 / 实数 / 布尔 / 点 / 路径 / 原样），
    /// 读取器只管三件事：还有没有、能不能当这个类型用、不合格报哪一类。
    ///
    /// 判定规则：
    ///   · 必需槽位为空 → Missing；可选槽位为空 → 返回 false，调用方取默认值；
    ///   · 文本槽：字符串照收，NIL 视作空串，其它类型 WrongType；
    ///   · 整数槽：short / int 直收；long 需在 int 范围内；double 需是整值；越界或带小数 → Invalid；
    ///   · 实数槽：double / float / short 收；
    ///   · 布尔槽：只认 T / NIL；
    ///   · 路径槽：可收「项目/表单[/控件]」单串，也可收连续的 项目名 + 表单名（+ 控件名）；
    ///             只给了一段但需要两段时判 Missing；
    ///   · 全部消费完仍有剩余 → TooMany。
    ///
    /// 任何失败都已按统一口径报过（弹窗或抑制），调用方只需 return nil。
    /// </summary>
    internal sealed class ArgReader
    {
        private readonly TypedValue[] _args;
        private readonly string _fn;
        private int _at;

        internal ArgReader(string functionName, ResultBuffer args)
        {
            _fn = string.IsNullOrEmpty(functionName) ? "dcl-?" : functionName;
            _args = Lisp.Arr(args);
        }

        /// <summary>当前游标（已消费的实参个数）。</summary>
        internal int Cursor
        {
            get { return _at; }
        }

        /// <summary>路径槽收尾时游标停在哪 —— 重建「路径 + 其余实参」时以它为界。</summary>
        internal int PathStop { get; private set; }

        /// <summary>实参是否已全部消费。</summary>
        internal bool Exhausted
        {
            get { return _at >= _args.Length; }
        }

        // ---------------- 推进 / 退回 ----------------

        /// <summary>看当前槽位。空槽：必需 → 报 Missing；可选 → 不动游标直接返回 false。</summary>
        private bool Peek(out TypedValue arg, bool optional)
        {
            if (_at < _args.Length)
            {
                arg = _args[_at];
                return true;
            }
            arg = default(TypedValue);
            if (!optional) Fault(ArgFault.Missing);
            return false;
        }

        /// <summary>槽位合格，游标前进一格。</summary>
        private bool Accept()
        {
            _at++;
            return true;
        }

        /// <summary>槽位不合格：报错，游标停在原地。</summary>
        private bool Reject(ArgFault kind)
        {
            Fault(kind);
            return false;
        }

        private void Fault(ArgFault kind)
        {
            OdclError.ReportArgument(_fn, _at, kind);
        }

        // ---------------- 各类型槽位 ----------------

        internal bool TakeText(out string text, bool optional = false)
        {
            text = null;
            TypedValue arg;
            if (!Peek(out arg, optional)) return false;
            if (ArgShape.Void(arg))
            {
                text = string.Empty;
                return Accept();
            }
            string s = arg.Value as string;
            if (s == null) return Reject(ArgFault.WrongType);
            text = s;
            return Accept();
        }

        internal bool TakeInt(out int number, bool optional = false)
        {
            number = 0;
            TypedValue arg;
            if (!Peek(out arg, optional)) return false;
            ArgVerdict verdict = ArgShape.ToInteger(arg.Value, out number);
            if (verdict == ArgVerdict.NotANumber) return Reject(ArgFault.WrongType);
            if (verdict == ArgVerdict.NotUsable) return Reject(ArgFault.Invalid);
            return Accept();
        }

        internal bool TakeReal(out double real, bool optional = false)
        {
            real = 0;
            TypedValue arg;
            if (!Peek(out arg, optional)) return false;
            if (!ArgShape.ToReal(arg.Value, out real)) return Reject(ArgFault.WrongType);
            return Accept();
        }

        internal bool TakeFlag(out bool flag, bool optional = false)
        {
            flag = false;
            TypedValue arg;
            if (!Peek(out arg, optional)) return false;
            if (ArgShape.True(arg))
            {
                flag = true;
                return Accept();
            }
            if (ArgShape.Void(arg)) return Accept();
            return Reject(ArgFault.WrongType);
        }

        internal bool TakePoint(out double x, out double y, out double z, bool optional = false)
        {
            x = y = z = 0;
            TypedValue arg;
            if (!Peek(out arg, optional)) return false;
            if (!ArgShape.ToPoint(arg.Value, out x, out y, out z)) return Reject(ArgFault.WrongType);
            return Accept();
        }

        /// <summary>原样取一格，不做类型判断（值可以是 T / nil / 整数 / 字符串）。</summary>
        internal bool TakeRaw(out TypedValue raw, bool optional = false)
        {
            raw = default(TypedValue);
            if (!Peek(out raw, optional)) return false;
            return Accept();
        }

        /// <summary>表单槽 = 两段路径。</summary>
        internal bool TakeFormKey(out string key)
        {
            return TakePath(out key, 2);
        }

        /// <summary>
        /// 路径槽：读 1 ~ maxParts 段连续字符串，用 '/' 拼起来。
        /// 首段已含 '/' 就整串当路径；只给一段却要求两段 → Missing。
        /// </summary>
        internal bool TakePath(out string key, int maxParts)
        {
            key = null;
            TypedValue head;
            if (!Peek(out head, false)) return false;
            if (ArgShape.Void(head)) return Reject(ArgFault.Nil);
            string first = head.Value as string;
            if (first == null) return Reject(ArgFault.WrongType);

            if (first.IndexOf('/') > 0)
            {
                key = first;
                Accept();
                PathStop = _at;
                return true;
            }

            var segs = new List<string> { first };
            int scan = _at + 1;
            while (segs.Count < maxParts && scan < _args.Length && _args[scan].Value is string next)
            {
                segs.Add(next);
                scan++;
            }

            if (segs.Count == 1 && maxParts > 1) return Reject(ArgFault.Missing);

            key = string.Join("/", segs.ToArray());
            _at = scan;
            PathStop = _at;
            return true;
        }

        /// <summary>收尾检查：还有没消费的实参 → TooMany。</summary>
        internal bool RejectExtra()
        {
            if (_at < _args.Length) return Reject(ArgFault.TooMany);
            return true;
        }

        /// <summary>路径指向的表单/控件不存在。</summary>
        internal void ReportMissingObject()
        {
            OdclError.ReportArgument(_fn, Math.Max(0, _at - 1), ArgFault.NoObject);
        }
    }

    /// <summary>整数槽的三态结论：合格 / 根本不是数字 / 是数字但不能当整数用。</summary>
    internal enum ArgVerdict
    {
        Ok,
        NotANumber,
        NotUsable
    }

    /// <summary>实参类型判定 —— 只回答「能不能当某类型用」，不碰游标、不报错。</summary>
    internal static class ArgShape
    {
        internal static bool Void(TypedValue arg)
        {
            return arg.Value == null || arg.TypeCode == (short)LispDataType.Nil;
        }

        internal static bool True(TypedValue arg)
        {
            return arg.TypeCode == (short)LispDataType.T_atom;
        }

        internal static ArgVerdict ToInteger(object value, out int number)
        {
            number = 0;
            if (value is short)
            {
                number = (short)value;
                return ArgVerdict.Ok;
            }
            if (value is int)
            {
                number = (int)value;
                return ArgVerdict.Ok;
            }
            if (value is long)
            {
                long wide = (long)value;
                if (wide < int.MinValue || wide > int.MaxValue) return ArgVerdict.NotUsable;
                number = (int)wide;
                return ArgVerdict.Ok;
            }
            if (value is double)
            {
                double real = (double)value;
                if (real < int.MinValue || real > int.MaxValue) return ArgVerdict.NotUsable;
                int truncated = (int)real;
                if (Math.Abs(real - truncated) > 0.00000001) return ArgVerdict.NotUsable;
                number = truncated;
                return ArgVerdict.Ok;
            }
            return ArgVerdict.NotANumber;
        }

        internal static bool ToReal(object value, out double real)
        {
            real = 0;
            if (value is double)
            {
                real = (double)value;
                return true;
            }
            if (value is float)
            {
                real = (float)value;
                return true;
            }
            if (value is short)
            {
                real = (short)value;
                return true;
            }
            return false;
        }

        internal static bool ToPoint(object value, out double x, out double y, out double z)
        {
            x = y = z = 0;
            double[] triple = value as double[];
            if (triple != null && (triple.Length == 2 || triple.Length == 3))
            {
                x = triple[0];
                y = triple[1];
                z = triple.Length == 3 ? triple[2] : 0;
                return true;
            }
            if (value == null) return false;
            Type t = value.GetType();
            if (!t.Name.StartsWith("Point")) return false;
            var px = t.GetProperty("X");
            var py = t.GetProperty("Y");
            if (px == null || py == null) return false;
            x = Convert.ToDouble(px.GetValue(value, null), CultureInfo.InvariantCulture);
            y = Convert.ToDouble(py.GetValue(value, null), CultureInfo.InvariantCulture);
            var pz = t.GetProperty("Z");
            z = pz != null ? Convert.ToDouble(pz.GetValue(value, null), CultureInfo.InvariantCulture) : 0;
            return true;
        }
    }
}
