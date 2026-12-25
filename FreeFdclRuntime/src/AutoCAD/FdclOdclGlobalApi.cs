using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
// 平台命名空间（Autodesk.AutoCAD / ZwSoft.ZwCAD / Gssoft.Gscad）由 PlatformUsings.cs 统一映射。

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// ODCL 官方「Functions」索引里的 34 个顶层全局函数（dcl-MessageBox / dcl-GetVersion /
    /// dcl-SelectLineWeight / dcl-AttachXref ...）的运行时实现。
    ///
    /// 这 34 个名字在官方文档里不属于任何控件族，参数形态又各不相同（可选参数、列表参数、
    /// 点参数混排），所以不走 DclCompatApi 的「族-动作」分派，直接由 [LispFunction] 注册。
    /// 垫片生成时 NativeDclNames() 会自动把它们从自动包装里排除，并照常生成 fdcl-* 别名。
    ///
    /// 约定：
    ///   · 永不把异常抛回 CAD：每个入口 catch 后交给 FdclGuard.LispError；
    ///   · 缺参/类型不对时按官方默认值兜底，返回 nil 表示失败（不弹模态框）；
    ///   · 所有会弹窗的函数（MessageBox / SelectFiles / SelectFolder / SelectLineType /
    ///     SelectLineWeight / SelectFolder）都在 CAD 主线程的 LISP 调用栈里同步执行，
    ///     和 AutoCAD 自带的 getfiled 一个性质，不涉及 FDCL 窗口宿主。
    /// </summary>
    internal static class FdclOdclGlobalApi
    {
        /// <summary>对外报告的 ODCL 兼容版本：老脚本用 (>= (dcl-GetVersion) 9.0) 分支，报 9.2 走新路径。</summary>
        private const double CompatVersion = 9.2;
        private const string CompatVersionEx = "9.2.0.0";

        private const string Tag = "[Fdcl] ";

        // ============================================================
        //  实参读取：按逻辑参数走（列表参数占多个 TypedValue，不能按下标硬取）
        // ============================================================

        private sealed class OdclArgs
        {
            private readonly TypedValue[] _v;
            private int _i;

            public OdclArgs(ResultBuffer args)
            {
                _v = Lisp.Arr(args);
            }

            public bool More
            {
                get { return _i < _v.Length; }
            }

            /// <summary>读下一个逻辑参数：nil→null；字符串→string；整数→long；实数→double；T→true；列表→List&lt;object&gt;。</summary>
            public object Next()
            {
                if (_i >= _v.Length) return null;
                return ReadValue();
            }

            private object ReadValue()
            {
                TypedValue tv = _v[_i++];
                short code = tv.TypeCode;
                if (code == (short)LispDataType.ListBegin)
                {
                    var list = new List<object>();
                    while (_i < _v.Length)
                    {
                        if (_v[_i].TypeCode == (short)LispDataType.ListEnd) { _i++; break; }
                        list.Add(ReadValue());
                    }
                    return list;
                }
                if (code == (short)LispDataType.ListEnd) return null;
                if (code == (short)LispDataType.Nil || code == (short)LispDataType.None || tv.Value == null) return null;
                if (code == (short)LispDataType.T_atom) return true;
                object v = tv.Value;
                string s = v as string;
                if (s != null) return s;
                if (v is int || v is short || v is long || v is byte) return Convert.ToInt64(v, CultureInfo.InvariantCulture);
                if (v is double || v is float) return Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (v is bool) return (bool)v ? (object)true : null;
                // CAD 自带的「点」值类型（getpoint 的返回值）不是 LISP 列表，反射取 X/Y/Z 归一成列表
                double px, py, pz;
                if (TryXyz(v, out px, out py, out pz)) return new List<object> { px, py, pz };
                return Lisp.Text(tv);
            }
        }

        private static string AsText(object v)
        {
            if (v == null) return null;
            string s = v as string;
            if (s != null) return s;
            if (v is bool) return (bool)v ? "T" : "nil";
            if (v is long) return ((long)v).ToString(CultureInfo.InvariantCulture);
            if (v is double) return ((double)v).ToString("0.############", CultureInfo.InvariantCulture);
            return null;   // 列表等：不是文本
        }

        private static int AsInt(object v, int fallback)
        {
            if (v == null) return fallback;
            if (v is long) return (int)(long)v;
            if (v is double) return (int)Math.Round((double)v);
            if (v is bool) return (bool)v ? 1 : 0;
            string s = v as string;
            if (s != null)
            {
                int i;
                if (int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) return i;
                double d;
                if (double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return (int)Math.Round(d);
            }
            return fallback;
        }

        private static double AsDouble(object v, double fallback)
        {
            if (v == null) return fallback;
            if (v is long) return (long)v;
            if (v is double) return (double)v;
            if (v is bool) return (bool)v ? 1.0 : 0.0;
            string s = v as string;
            if (s != null)
            {
                double d;
                if (double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            }
            return fallback;
        }

        private static bool AsBool(object v, bool fallback)
        {
            if (v == null) return fallback;
            if (v is bool) return (bool)v;
            if (v is long) return (long)v != 0;
            if (v is double) return Math.Abs((double)v) > double.Epsilon;
            string s = v as string;
            if (s != null)
            {
                s = s.Trim().ToUpperInvariant();
                if (s == "NIL" || s == "" || s == "0" || s == "FALSE" || s == "F") return false;
            }
            return true;
        }

        private static bool TryXyz(object v, out double x, out double y, out double z)
        {
            x = y = z = 0;
            if (v == null) return false;
            try
            {
                Type t = v.GetType();
                PropertyInfo px = t.GetProperty("X"), py = t.GetProperty("Y"), pz = t.GetProperty("Z");
                if (px == null || py == null || pz == null) return false;
                object ox = px.GetValue(v, null), oy = py.GetValue(v, null), oz = pz.GetValue(v, null);
                if (!(ox is double) || !(oy is double) || !(oz is double)) return false;
                x = (double)ox; y = (double)oy; z = (double)oz;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>读点参数：接受 (x y) / (x y z) 列表、CAD 点值类型、或两个连续数字。</summary>
        private static bool AsPoint(object v, out double x, out double y, out double z)
        {
            x = y = z = 0;
            if (v == null) return false;
            IList<object> list = v as IList<object>;
            if (list != null)
            {
                if (list.Count < 2) return false;
                x = AsDouble(list[0], double.NaN);
                y = AsDouble(list[1], double.NaN);
                z = list.Count > 2 ? AsDouble(list[2], 0.0) : 0.0;
                return !double.IsNaN(x) && !double.IsNaN(y) && !double.IsNaN(z);
            }
            if (TryXyz(v, out x, out y, out z)) return true;
            double dx = AsDouble(v, double.NaN);
            if (double.IsNaN(dx)) return false;
            x = dx;
            return false;   // 单个数不算点
        }

        private static string[] AsStringList(object v)
        {
            var result = new List<string>();
            if (v == null) return result.ToArray();
            string s = v as string;
            if (s != null)
            {
                // 与 Lisp.StringList 的口径一致：单串按 \n 或 | 拆（DCL 老写法）
                foreach (string part in s.Replace("\r\n", "\n").Replace('\r', '\n').Split(new[] { '\n' }, StringSplitOptions.None))
                {
                    if (part.Length > 0) result.Add(part);
                }
                return result.ToArray();
            }
            IList<object> list = v as IList<object>;
            if (list != null)
            {
                foreach (object item in list)
                {
                    string t = AsText(item);
                    if (!string.IsNullOrEmpty(t)) result.Add(t);
                }
            }
            return result.ToArray();
        }

        private static Document Doc()
        {
            try { return AcApp.DocumentManager.MdiActiveDocument; }
            catch { return null; }
        }

        // ============================================================
        //  版本 / 环境信息
        // ============================================================

        private static ResultBuffer Guard(string name, Func<ResultBuffer> body)
        {
            try { return body(); }
            catch (Exception ex) { return FdclGuard.LispError(name, ex); }
        }

        /// <summary>(dcl-GetVersion) → 兼容版本号（实数，主版本.次版本）。</summary>
        [LispFunction("dcl-GetVersion")]
        [LispFunction("dcl_GetVersion")]
        public static ResultBuffer GetVersion(ResultBuffer args)
        {
            return Guard("dcl-GetVersion", delegate { return Lisp.ToReal(CompatVersion); });
        }

        /// <summary>(dcl-GetVersionEx) → 完整版本串 "主.次.三.四"。</summary>
        [LispFunction("dcl-GetVersionEx")]
        [LispFunction("dcl_GetVersionEx")]
        public static ResultBuffer GetVersionEx(ResultBuffer args)
        {
            return Guard("dcl-GetVersionEx", delegate { return Lisp.ToStr(CompatVersionEx); });
        }

        /// <summary>(dcl-GetScreenSize) → 主显示器工作区宽高（像素）(Width Height)。</summary>
        [LispFunction("dcl-GetScreenSize")]
        [LispFunction("dcl_GetScreenSize")]
        public static ResultBuffer GetScreenSize(ResultBuffer args)
        {
            return Guard("dcl-GetScreenSize", delegate
            {
                try
                {
                    System.Drawing.Rectangle wa = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                    return Lisp.ToNestedList(new object[] { wa.Width, wa.Height });
                }
                catch
                {
                    double dw = System.Windows.SystemParameters.PrimaryScreenWidth;
                    double dh = System.Windows.SystemParameters.PrimaryScreenHeight;
                    return Lisp.ToNestedList(new object[] { (int)Math.Round(dw), (int)Math.Round(dh) });
                }
            });
        }

        /// <summary>(dcl-GetMouseCoords) → 当前鼠标在虚拟屏幕上的显示坐标 (X Y)。</summary>
        [LispFunction("dcl-GetMouseCoords")]
        [LispFunction("dcl_GetMouseCoords")]
        public static ResultBuffer GetMouseCoords(ResultBuffer args)
        {
            return Guard("dcl-GetMouseCoords", delegate
            {
                POINT pt;
                if (!GetCursorPos(out pt)) return Lisp.ToNil();
                return Lisp.ToNestedList(new object[] { (double)pt.X, (double)pt.Y });
            });
        }

        /// <summary>(dcl-GetDwgMouseCoords) → 当前鼠标在活动视口里的图纸坐标（WCS 3D 点）。</summary>
        [LispFunction("dcl-GetDwgMouseCoords")]
        [LispFunction("dcl_GetDwgMouseCoords")]
        public static ResultBuffer GetDwgMouseCoords(ResultBuffer args)
        {
            return Guard("dcl-GetDwgMouseCoords", delegate
            {
                Document doc = Doc();
                if (doc == null) return Lisp.ToNil();
                POINT pt;
                if (!GetCursorPos(out pt)) return Lisp.ToNil();
                // 像素坐标口径与 ObjectARX 的 acedCoordFromPixelToWorld 一致：
                // 相对「当前图形的绘图窗口」客户区，所以先 ScreenToClient(doc.Window.Handle)。
                IntPtr view = DocWindowHandle(doc);
                if (view != IntPtr.Zero) ScreenToClient(view, ref pt);
                try
                {
                    Editor ed = doc.Editor;
                    MethodInfo mi = ed.GetType().GetMethod("PointToWorld", new[] { typeof(System.Drawing.Point) });
                    if (mi == null) return Lisp.ToNil();
                    object p = mi.Invoke(ed, new object[] { new System.Drawing.Point(pt.X, pt.Y) });
                    double x, y, z;
                    if (p != null && TryXyz(p, out x, out y, out z)
                        && !double.IsNaN(x) && !double.IsNaN(y) && !double.IsInfinity(x) && !double.IsInfinity(y))
                    {
                        return Lisp.ToNestedList(new object[] { x, y, z });
                    }
                }
                catch (Exception ex)
                {
                    FdclSession.Log(Tag + "GetDwgMouseCoords 失败：" + ex.Message);
                }
                return Lisp.ToNil();
            });
        }

        private static IntPtr DocWindowHandle(Document doc)
        {
            try
            {
                object w = doc.GetType().GetProperty("Window").GetValue(doc, null);
                if (w == null) return IntPtr.Zero;
                object h = w.GetType().GetProperty("Handle").GetValue(w, null);
                if (h is IntPtr) return (IntPtr)h;
                if (h is long) return new IntPtr((long)h);
            }
            catch { }
            return IntPtr.Zero;
        }

        // ============================================================
        //  Twips / 颜色换算
        // ============================================================

        private static int Dpi(bool horizontal)
        {
            IntPtr dc = IntPtr.Zero;
            try
            {
                dc = GetDC(IntPtr.Zero);
                if (dc != IntPtr.Zero)
                {
                    int dpi = GetDeviceCaps(dc, horizontal ? 88 : 90);   // LOGPIXELSX / LOGPIXELSY
                    if (dpi > 0) return dpi;
                }
            }
            catch { }
            finally
            {
                if (dc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, dc);
            }
            return 96;
        }

        private static int PixelsToTwips(int pixels, bool horizontal)
        {
            return (int)Math.Round(pixels * 1440.0 / Dpi(horizontal));
        }

        private static int TwipsToPixels(int twips, bool horizontal)
        {
            return (int)Math.Round(twips * Dpi(horizontal) / 1440.0);
        }

        [LispFunction("dcl-XPixelsToTwips")]
        [LispFunction("dcl_XPixelsToTwips")]
        public static ResultBuffer XPixelsToTwips(ResultBuffer args)
        {
            return Guard("dcl-XPixelsToTwips", delegate
            {
                var rd = new OdclArgs(args);
                int px = AsInt(rd.Next(), 0);
                return Lisp.ToInt(PixelsToTwips(px, true));
            });
        }

        [LispFunction("dcl-XTwipsToPixels")]
        [LispFunction("dcl_XTwipsToPixels")]
        public static ResultBuffer XTwipsToPixels(ResultBuffer args)
        {
            return Guard("dcl-XTwipsToPixels", delegate
            {
                var rd = new OdclArgs(args);
                int tw = AsInt(rd.Next(), 0);
                return Lisp.ToInt(TwipsToPixels(tw, true));
            });
        }

        [LispFunction("dcl-YPixelsToTwips")]
        [LispFunction("dcl_YPixelsToTwips")]
        public static ResultBuffer YPixelsToTwips(ResultBuffer args)
        {
            return Guard("dcl-YPixelsToTwips", delegate
            {
                var rd = new OdclArgs(args);
                int px = AsInt(rd.Next(), 0);
                return Lisp.ToInt(PixelsToTwips(px, false));
            });
        }

        [LispFunction("dcl-YTwipsToPixels")]
        [LispFunction("dcl_YTwipsToPixels")]
        public static ResultBuffer YTwipsToPixels(ResultBuffer args)
        {
            return Guard("dcl-YTwipsToPixels", delegate
            {
                var rd = new OdclArgs(args);
                int tw = AsInt(rd.Next(), 0);
                return Lisp.ToInt(TwipsToPixels(tw, false));
            });
        }

        private static int PackOle(int r, int g, int b)
        {
            return (Math.Max(0, Math.Min(255, r)))
                   | (Math.Max(0, Math.Min(255, g)) << 8)
                   | (Math.Max(0, Math.Min(255, b)) << 16);
        }

        /// <summary>颜色整数 → OLEColor（Windows COLORREF：0x00BBGGRR，供 ActiveX 属性/方法使用）。</summary>
        private static bool TryOleColor(object v, out int ole)
        {
            ole = 0;
            if (v == null) return false;

            // 三元组 (R G B)
            IList<object> rgb = v as IList<object>;
            if (rgb != null)
            {
                if (rgb.Count < 3) return false;
                int r = AsInt(rgb[0], -1), g = AsInt(rgb[1], -1), b = AsInt(rgb[2], -1);
                if (r < 0 || g < 0 || b < 0) return false;
                ole = PackOle(r, g, b);
                return true;
            }

            string s = v as string;
            if (s != null)
            {
                int parsed;
                if (!int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)) return false;
                v = (long)parsed;
            }

            if (v is double) v = (long)Math.Round((double)v);
            if (!(v is long)) return false;
            long raw = (long)v;

            if (raw >= 0 && raw <= 7)
            {
                // ACI 基本 7 色 + 黑
                switch ((int)raw)
                {
                    case 0: ole = PackOle(0, 0, 0); return true;
                    case 1: ole = PackOle(255, 0, 0); return true;
                    case 2: ole = PackOle(255, 255, 0); return true;
                    case 3: ole = PackOle(0, 255, 0); return true;
                    case 4: ole = PackOle(0, 255, 255); return true;
                    case 5: ole = PackOle(0, 0, 255); return true;
                    case 6: ole = PackOle(255, 0, 255); return true;
                    case 7: ole = PackOle(255, 255, 255); return true;
                }
            }

            if (raw >= 8 && raw <= 255)
            {
                try
                {
                    CadColor c = CadColor.FromColorIndex(CadColorMethod.ByAci, (short)raw);
                    ole = PackOle(c.Red, c.Green, c.Blue);
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            if (raw == 256)
            {
                // ByLayer：取当前图层颜色
                try
                {
                    Document doc = Doc();
                    if (doc != null)
                    {
                        using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                        {
                            var rec = tr.GetObject(doc.Database.Clayer, OpenMode.ForRead) as CadLayerTableRecord;
                            if (rec != null && rec.Color != null)
                            {
                                ole = PackOle(rec.Color.Red, rec.Color.Green, rec.Color.Blue);
                                tr.Commit();
                                return true;
                            }
                            tr.Commit();
                        }
                    }
                }
                catch { }
                ole = PackOle(255, 255, 255);
                return true;
            }

            if (raw > 256)
            {
                // 超出 ACI 范围：按位编码的 RGB（与 OLEColor 同口径，COLORREF）
                ole = (int)(raw & 0xFFFFFFL);
                return true;
            }

            // 负数：逻辑色
            int idx = (int)raw;
            if (idx <= -1 && idx >= -21)
            {
                // -1 → COLOR_SCROLLBAR(0)，-2 → COLOR_DESKTOP(1) …… 依次递增；-7/-8 与系统表一致
                int sys = (-idx) - 1;
                ole = (int)(GetSysColor(sys) & 0xFFFFFF);
                return true;
            }
            if (idx == -22)
            {
                ole = PackOle(0, 0, 0);        // 模型空间背景（深色主题默认黑）
                return true;
            }
            if (idx == -23)
            {
                ole = PackOle(255, 255, 255);  // 布局空间背景（浅色默认白）
                return true;
            }
            if (idx == -24)
            {
                ole = 0;                        // 透明：ActiveX 没有透明色，退化为黑
                return true;
            }
            return false;
        }

        /// <summary>(dcl-GetOLEColorValue AcadColor) → OLEColor 整数。</summary>
        [LispFunction("dcl-GetOLEColorValue")]
        [LispFunction("dcl_GetOLEColorValue")]
        public static ResultBuffer GetOLEColorValue(ResultBuffer args)
        {
            return Guard("dcl-GetOLEColorValue", delegate
            {
                var rd = new OdclArgs(args);
                if (!rd.More) return Lisp.ToNil();
                object v = rd.Next();
                int ole;
                if (!TryOleColor(v, out ole)) return Lisp.ToNil();
                return Lisp.ToInt(ole);
            });
        }

        // ============================================================
        //  文件 / 文件夹
        // ============================================================

        /// <summary>(dcl-DirFiles FolderPath [Filter]) → 匹配的文件完整路径列表。</summary>
        [LispFunction("dcl-DirFiles")]
        [LispFunction("dcl_DirFiles")]
        public static ResultBuffer DirFiles(ResultBuffer args)
        {
            return Guard("dcl-DirFiles", delegate
            {
                var rd = new OdclArgs(args);
                string folder = AsText(rd.Next());
                if (string.IsNullOrEmpty(folder)) return Lisp.ToNil();
                string filter = rd.More ? AsText(rd.Next()) : null;
                if (string.IsNullOrEmpty(filter)) filter = "*";
                try
                {
                    if (!Directory.Exists(folder)) return Lisp.ToNil();
                    string[] files = Directory.GetFiles(folder, filter);
                    Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                    return files.Length == 0 ? Lisp.ToNil() : Lisp.ToStrList(files);
                }
                catch (Exception ex)
                {
                    FdclSession.Log(Tag + "DirFiles 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
            });
        }

        /// <summary>(dcl-SelectFiles {FileTypes} {Title} {DefaultDirectory}) → 选中的文件完整路径列表 / nil。</summary>
        [LispFunction("dcl-SelectFiles")]
        [LispFunction("dcl_SelectFiles")]
        public static ResultBuffer SelectFiles(ResultBuffer args)
        {
            return Guard("dcl-SelectFiles", delegate
            {
                var rd = new OdclArgs(args);
                string[] types = rd.More ? AsStringList(rd.Next()) : new string[0];
                string title = rd.More ? AsText(rd.Next()) : null;
                string dir = rd.More ? AsText(rd.Next()) : null;
                try
                {
                    using (var dlg = new System.Windows.Forms.OpenFileDialog())
                    {
                        dlg.Title = string.IsNullOrEmpty(title) ? "选择文件" : title;
                        dlg.Multiselect = true;
                        dlg.CheckFileExists = true;
                        var parts = new List<string>();
                        foreach (string t in types)
                        {
                            if (!string.IsNullOrEmpty(t)) parts.Add(t);
                        }
                        dlg.Filter = parts.Count > 0 ? string.Join("|", parts.ToArray()) : "所有文件 (*.*)|*.*";
                        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
                        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return Lisp.ToNil();
                        string[] picked = dlg.FileNames;
                        return picked == null || picked.Length == 0 ? Lisp.ToNil() : Lisp.ToStrList(picked);
                    }
                }
                catch (Exception ex)
                {
                    FdclSession.Log(Tag + "SelectFiles 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
            });
        }

        /// <summary>(dcl-SelectFolder Title {DefaultDirectory} {RootFolder} {Flags}) → 文件夹路径 / nil。</summary>
        [LispFunction("dcl-SelectFolder")]
        [LispFunction("dcl_SelectFolder")]
        public static ResultBuffer SelectFolder(ResultBuffer args)
        {
            return Guard("dcl-SelectFolder", delegate
            {
                var rd = new OdclArgs(args);
                string title = AsText(rd.Next());
                string def = rd.More ? AsText(rd.Next()) : null;
                string root = rd.More ? AsText(rd.Next()) : null;
                int flags = rd.More ? AsInt(rd.Next(), 1) : 1;
                try
                {
                    using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
                    {
                        dlg.Description = string.IsNullOrEmpty(title) ? "选择文件夹" : title;
                        // Flags 的 bit 9（512）= 不显示「新建文件夹」按钮
                        dlg.ShowNewFolderButton = (flags & 512) == 0;
                        if (!string.IsNullOrEmpty(def) && Directory.Exists(def)) dlg.SelectedPath = def;
                        else if (!string.IsNullOrEmpty(root) && Directory.Exists(root)) dlg.SelectedPath = root;
                        return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK ? Lisp.ToStr(dlg.SelectedPath) : Lisp.ToNil();
                    }
                }
                catch (Exception ex)
                {
                    FdclSession.Log(Tag + "SelectFolder 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
            });
        }

        // ============================================================
        //  消息框 / 外壳调用
        // ============================================================

        /// <summary>(dcl-MessageBox Message {Title} {ButtonStyle} {IconStyle} ...) → 1..7。</summary>
        [LispFunction("dcl-MessageBox")]
        [LispFunction("dcl_MessageBox")]
        public static ResultBuffer MessageBox(ResultBuffer args)
        {
            return Guard("dcl-MessageBox", delegate
            {
                var rd = new OdclArgs(args);
                if (!rd.More) return Lisp.ToNil();
                string message = AsText(rd.Next()) ?? string.Empty;
                string title = rd.More ? AsText(rd.Next()) : null;
                int style = rd.More ? AsInt(rd.Next(), 2) : 2;
                int icon = rd.More ? AsInt(rd.Next(), 0) : 0;
                uint flags = MessageStyleFlags(style) | MessageIconFlags(icon);
                if (string.IsNullOrEmpty(title))
                    title = OdclError.Language == 1 ? "FDCL Runtime" : "FDCL 运行时";
                try
                {
                    int r = MessageBoxNative(OdclError.MainWindowHandle(), message, title, flags | MB_TOPMOST | MB_SETFOREGROUND);
                    return Lisp.ToInt(r);
                }
                catch (Exception ex)
                {
                    FdclSession.Log(Tag + "MessageBox 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
            });
        }

        private static uint MessageStyleFlags(int buttonStyle)
        {
            switch (buttonStyle)
            {
                case 1: return MB_ABORTRETRYIGNORE | MB_DEFBUTTON1;
                case 2: return MB_OK;
                case 3: return MB_OKCANCEL | MB_DEFBUTTON1;
                case 4: return MB_RETRYCANCEL | MB_DEFBUTTON1;
                case 5: return MB_YESNO | MB_DEFBUTTON1;
                case 6: return MB_YESNOCANCEL | MB_DEFBUTTON1;
                case 11: return MB_ABORTRETRYIGNORE | MB_DEFBUTTON2;
                case 13: return MB_OKCANCEL | MB_DEFBUTTON2;
                case 14: return MB_RETRYCANCEL | MB_DEFBUTTON2;
                case 15: return MB_YESNO | MB_DEFBUTTON2;
                case 16: return MB_YESNOCANCEL | MB_DEFBUTTON2;
                case 21: return MB_ABORTRETRYIGNORE | MB_DEFBUTTON3;
                case 26: return MB_YESNOCANCEL | MB_DEFBUTTON3;
                default: return MB_OK;
            }
        }

        private static uint MessageIconFlags(int iconStyle)
        {
            switch (iconStyle)
            {
                case 1: return MB_ICONWARNING;
                case 2: return MB_ICONINFORMATION;
                case 3: return MB_ICONQUESTION;
                case 4: return MB_ICONERROR;
                default: return 0;
            }
        }

        /// <summary>(dcl-NavigateToURL URL) → 用系统默认程序打开链接。</summary>
        [LispFunction("dcl-NavigateToURL")]
        [LispFunction("dcl_NavigateToURL")]
        public static ResultBuffer NavigateToURL(ResultBuffer args)
        {
            return Guard("dcl-NavigateToURL", delegate
            {
                var rd = new OdclArgs(args);
                string url = AsText(rd.Next());
                if (string.IsNullOrEmpty(url)) return Lisp.ToNil();
                url = url.Trim();
                if (url.IndexOf("://", StringComparison.Ordinal) < 0
                    && !url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                    && !url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                    && !url.StartsWith("http:", StringComparison.OrdinalIgnoreCase)
                    && !url.StartsWith("https:", StringComparison.OrdinalIgnoreCase))
                {
                    url = "https://" + url;
                }
                return ShellOpen(url) ? Lisp.ToT() : Lisp.ToNil();
            });
        }

        /// <summary>(dcl-ActivateEmail Email {Parameters}) → 用默认邮件客户端新建邮件。</summary>
        [LispFunction("dcl-ActivateEmail")]
        [LispFunction("dcl_ActivateEmail")]
        public static ResultBuffer ActivateEmail(ResultBuffer args)
        {
            return Guard("dcl-ActivateEmail", delegate
            {
                var rd = new OdclArgs(args);
                string email = AsText(rd.Next());
                if (string.IsNullOrEmpty(email)) return Lisp.ToNil();
                string param = rd.More ? AsText(rd.Next()) : null;
                string url = "mailto:" + email.Trim();
                if (!string.IsNullOrEmpty(param))
                {
                    string p = param.Trim();
                    if (p.StartsWith("?", StringComparison.Ordinal)) p = p.Substring(1);
                    if (p.Length > 0) url += "?" + p;
                }
                return ShellOpen(url) ? Lisp.ToT() : Lisp.ToNil();
            });
        }

        private static bool ShellOpen(string target)
        {
            try
            {
                var psi = new ProcessStartInfo(target) { UseShellExecute = true };
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                FdclSession.Log(Tag + "打开外部链接失败：" + ex.Message);
                return false;
            }
        }

        /// <summary>(dcl-RegisterActiveXCtrl FilePath) → 静默调用 regsvr32 注册 COM 组件。</summary>
        [LispFunction("dcl-RegisterActiveXCtrl")]
        [LispFunction("dcl_RegisterActiveXCtrl")]
        public static ResultBuffer RegisterActiveXCtrl(ResultBuffer args)
        {
            return Guard("dcl-RegisterActiveXCtrl", delegate
            {
                var rd = new OdclArgs(args);
                string file = AsText(rd.Next());
                if (string.IsNullOrEmpty(file)) return Lisp.ToNil();
                try
                {
                    string full = Path.GetFullPath(file.Trim());
                    if (!File.Exists(full)) return Lisp.ToNil();
                    var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "regsvr32.exe"),
                        "/s \"" + full + "\"")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    };
                    using (Process p = Process.Start(psi))
                    {
                        if (p == null) return Lisp.ToNil();
                        if (!p.WaitForExit(60000))
                        {
                            try { p.Kill(); } catch { }
                            return Lisp.ToNil();
                        }
                        return p.ExitCode == 0 ? Lisp.ToT() : Lisp.ToNil();
                    }
                }
                catch (Exception ex)
                {
                    FdclSession.Log(Tag + "RegisterActiveXCtrl 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
            });
        }

        /// <summary>(dcl-GetHardDriveSize "C:") → 驱动器总容量（字节，实数）。</summary>
        [LispFunction("dcl-GetHardDriveSize")]
        [LispFunction("dcl_GetHardDriveSize")]
        public static ResultBuffer GetHardDriveSize(ResultBuffer args)
        {
            return Guard("dcl-GetHardDriveSize", delegate
            {
                var rd = new OdclArgs(args);
                string letter = AsText(rd.Next());
                if (string.IsNullOrEmpty(letter)) return Lisp.ToNil();
                letter = letter.Trim();
                if (letter.Length == 1) letter += ":";
                else if (letter.Length >= 2 && letter[1] != ':') letter = letter.Substring(0, 1) + ":";
                try
                {
                    var di = new DriveInfo(letter.Substring(0, 2));
                    if (!di.IsReady) return Lisp.ToNil();
                    return Lisp.ToReal((double)di.TotalSize);
                }
                catch
                {
                    return Lisp.ToNil();
                }
            });
        }

        // ============================================================
        //  自动更新开关（本运行时不做在线检查，只如实记录开关状态）
        // ============================================================

        private const string SettingsKeyPath = @"Software\FreePress\FDCL";

        /// <summary>(dcl-SetAutoUpdateCheck {Enable}) → 记录开关，返回 T。</summary>
        [LispFunction("dcl-SetAutoUpdateCheck")]
        [LispFunction("dcl_SetAutoUpdateCheck")]
        public static ResultBuffer SetAutoUpdateCheck(ResultBuffer args)
        {
            return Guard("dcl-SetAutoUpdateCheck", delegate
            {
                var rd = new OdclArgs(args);
                bool enable = rd.More ? AsBool(rd.Next(), true) : false;
                try
                {
                    using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(SettingsKeyPath))
                    {
                        if (key != null) key.SetValue("AutoUpdateCheck", enable ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
                    }
                }
                catch (Exception ex)
                {
                    FdclSession.Log(Tag + "SetAutoUpdateCheck 写设置失败：" + ex.Message);
                }
                return Lisp.ToT();
            });
        }

        /// <summary>(dcl-UpdateCheck) → 本运行时没有在线更新通道，如实返回 nil。</summary>
        [LispFunction("dcl-UpdateCheck")]
        [LispFunction("dcl_UpdateCheck")]
        public static ResultBuffer UpdateCheck(ResultBuffer args)
        {
            return Guard("dcl-UpdateCheck", delegate
            {
                FdclSession.Log(Tag + "UpdateCheck：未启用在线更新通道，返回 nil");
                return Lisp.ToNil();
            });
        }

        // ============================================================
        //  工程 / 变量句柄
        // ============================================================

        /// <summary>(dcl-GetProjects) → 已加载项目 key 列表。</summary>
        [LispFunction("dcl-GetProjects")]
        [LispFunction("dcl_GetProjects")]
        public static ResultBuffer GetProjects(ResultBuffer args)
        {
            return Guard("dcl-GetProjects", delegate
            {
                var names = new List<string>();
                foreach (FdclProjectInfo info in FdclSession.LoadedProjects)
                {
                    if (info != null && !string.IsNullOrEmpty(info.Key)) names.Add(info.Key);
                }
                return names.Count == 0 ? Lisp.ToNil() : Lisp.ToStrList(names);
            });
        }

        /// <summary>(dcl-UpdateVarNames) → 重新把 Proj/Form、Proj/Form/Tile 绑定成同名符号。</summary>
        [LispFunction("dcl-UpdateVarNames")]
        [LispFunction("dcl_UpdateVarNames")]
        public static ResultBuffer UpdateVarNames(ResultBuffer args)
        {
            return Guard("dcl-UpdateVarNames", delegate
            {
                try
                {
                    foreach (FdclProjectInfo info in FdclSession.LoadedProjects)
                    {
                        if (info != null) FdclLispApi.BindSymbols(info);
                    }
                }
                catch (Exception ex)
                {
                    FdclSession.Log(Tag + "UpdateVarNames 失败：" + ex.Message);
                }
                return Lisp.ToT();
            });
        }

        // ============================================================
        //  焦点
        // ============================================================

        /// <summary>(dcl-GetFocus) → (项目 表单 控件)；焦点不在 FDCL 控件上时返回 nil。</summary>
        [LispFunction("dcl-GetFocus")]
        [LispFunction("dcl_GetFocus")]
        public static ResultBuffer GetFocus(ResultBuffer args)
        {
            return Guard("dcl-GetFocus", delegate
            {
                string formPath, key;
                if (!FdclSession.TryGetFocus(out formPath, out key)) return Lisp.ToNil();
                if (string.IsNullOrEmpty(formPath) || string.IsNullOrEmpty(key)) return Lisp.ToNil();
                // 表单已经关了：焦点不算数
                bool alive = false;
                try { alive = FdclSession.FindForm(formPath) != null || FdclIpc.Find(formPath) != null; }
                catch { }
                if (!alive) return Lisp.ToNil();
                string project, form;
                if (!FdclSession.SplitFormPath(formPath, out project, out form))
                {
                    int cut = formPath.LastIndexOf('/');
                    if (cut <= 0) return Lisp.ToNil();
                    project = formPath.Substring(0, cut);
                    form = formPath.Substring(cut + 1);
                }
                return Lisp.ToNestedList(new object[] { project, form, key });
            });
        }

        // ============================================================
        //  命令行 / 重绘 / 延迟调用
        // ============================================================

        /// <summary>(dcl-SendString String) → 把字符串塞进当前图形命令行，立即返回。</summary>
        [LispFunction("dcl-SendString")]
        [LispFunction("dcl_SendString")]
        public static ResultBuffer SendString(ResultBuffer args)
        {
            return Guard("dcl-SendString", delegate
            {
                var rd = new OdclArgs(args);
                string s = AsText(rd.Next());
                if (string.IsNullOrEmpty(s)) return Lisp.ToNil();
                Document doc = Doc();
                if (doc == null) return Lisp.ToNil();
                try
                {
                    doc.SendStringToExecute(s, true, false, false);
                    return Lisp.ToT();
                }
                catch (Exception ex)
                {
                    FdclSession.Log(Tag + "SendString 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
            });
        }

        /// <summary>(dcl-ForceDwgRedraw) → 刷新绘图窗口（不重生成实体）。</summary>
        [LispFunction("dcl-ForceDwgRedraw")]
        [LispFunction("dcl_ForceDwgRedraw")]
        public static ResultBuffer ForceDwgRedraw(ResultBuffer args)
        {
            return Guard("dcl-ForceDwgRedraw", delegate
            {
                Document doc = Doc();
                if (doc == null) return Lisp.ToNil();
                try
                {
                    doc.Editor.UpdateScreen();
                    return Lisp.ToT();
                }
                catch (Exception ex)
                {
                    FdclSession.Log(Tag + "ForceDwgRedraw 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
            });
        }

        /// <summary>(dcl-SetCmdBarFocus) → 把输入焦点还给 CAD 窗口/命令行。</summary>
        [LispFunction("dcl-SetCmdBarFocus")]
        [LispFunction("dcl_SetCmdBarFocus")]
        public static ResultBuffer SetCmdBarFocus(ResultBuffer args)
        {
            return Guard("dcl-SetCmdBarFocus", delegate
            {
                try
                {
                    // 三家 CAD 的内部工具类同名结构 Internal.Utils，依次试 SetFocusToCommandLine / SetFocusToDwgView
                    Type utils = FindInternalUtils();
                    if (utils != null)
                    {
                        foreach (string method in new[] { "SetFocusToCommandLine", "SetFocusToDwgView" })
                        {
                            try
                            {
                                MethodInfo mi = utils.GetMethod(method, BindingFlags.Public | BindingFlags.Static);
                                if (mi != null)
                                {
                                    mi.Invoke(null, null);
                                    return Lisp.ToT();
                                }
                            }
                            catch { }
                        }
                    }
                    // 兜底：往命令行塞一个空串，AutoCAD 会把输入焦点切回命令行
                    Document doc = Doc();
                    if (doc != null)
                    {
                        doc.SendStringToExecute("\n", true, false, false);
                        return Lisp.ToT();
                    }
                }
                catch (Exception ex)
                {
                    FdclSession.Log(Tag + "SetCmdBarFocus 失败：" + ex.Message);
                }
                return Lisp.ToNil();
            });
        }

        private static Type FindInternalUtils()
        {
            try
            {
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string n = asm.GetName().Name ?? string.Empty;
                    if (n.IndexOf("mgd", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException ex) { types = ex.Types; }
                    if (types == null) continue;
                    foreach (Type t in types)
                    {
                        if (t != null && t.FullName != null && t.FullName.EndsWith(".Internal.Utils", StringComparison.Ordinal))
                            return t;
                    }
                }
            }
            catch { }
            return null;
        }

        // ---- 延迟调用：主线程空闲时到点再往命令行投 ----

        private sealed class DelayedItem
        {
            public int DueTick;
            public string Name;
        }

        private static readonly List<DelayedItem> Delayed = new List<DelayedItem>();
        private static readonly object DelayedGate = new object();
        private static bool _delayedHooked;

        /// <summary>(dcl-DelayedInvoke DelayMilliseconds LispFunctionName) → 定时执行一次无参 LISP 函数。</summary>
        [LispFunction("dcl-DelayedInvoke")]
        [LispFunction("dcl_DelayedInvoke")]
        public static ResultBuffer DelayedInvoke(ResultBuffer args)
        {
            return Guard("dcl-DelayedInvoke", delegate
            {
                var rd = new OdclArgs(args);
                int ms = AsInt(rd.Next(), -1);
                if (ms < 0) ms = 0;
                string name = AsText(rd.Next());
                if (string.IsNullOrEmpty(name)) return Lisp.ToNil();
                name = name.Trim();
                if (!IsSafeLispName(name)) return Lisp.ToNil();
                lock (DelayedGate)
                {
                    if (Delayed.Count > 256) Delayed.RemoveAt(0);
                    Delayed.Add(new DelayedItem { DueTick = Environment.TickCount + ms, Name = name });
                }
                HookDelayed();
                return Lisp.ToT();
            });
        }

        private static bool IsSafeLispName(string name)
        {
            foreach (char c in name)
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == ':' || c == '*' || c == '/' || c == '?' || c == '!' || c == '+' || c == '.' || c == '$')
                    continue;
                return false;
            }
            return name.Length > 0;
        }

        private static void HookDelayed()
        {
            if (_delayedHooked) return;
            try
            {
                AcApp.Idle += delegate { PumpDelayed(); };
                _delayedHooked = true;
            }
            catch (Exception ex)
            {
                FdclSession.Log(Tag + "DelayedInvoke 挂空闲泵失败：" + ex.Message);
            }
        }

        /// <summary>主线程空闲时调用：到期的延迟调用转成一条 SendStringToExecute。</summary>
        internal static void PumpDelayed()
        {
            try
            {
                List<string> due = null;
                lock (DelayedGate)
                {
                    if (Delayed.Count == 0) return;
                    int now = Environment.TickCount;
                    for (int i = Delayed.Count - 1; i >= 0; i--)
                    {
                        if ((int)(now - Delayed[i].DueTick) >= 0)
                        {
                            if (due == null) due = new List<string>();
                            due.Add(Delayed[i].Name);
                            Delayed.RemoveAt(i);
                        }
                    }
                }
                if (due == null || due.Count == 0) return;
                Document doc = Doc();
                if (doc == null) return;
                // 命令进行中不要插队（会报「无法重复进入 LISP」）：放回队列，下一轮空闲再试
                int flags = 0;
                try { flags = Convert.ToInt32(AcApp.GetSystemVariable("CMDACTIVE"), CultureInfo.InvariantCulture); } catch { flags = 0; }
                if (flags != 0)
                {
                    lock (DelayedGate)
                    {
                        foreach (string n in due) Delayed.Add(new DelayedItem { DueTick = Environment.TickCount + 200, Name = n });
                    }
                    return;
                }
                foreach (string n in due)
                {
                    string cmd = "(if (atoms-family 1 (list \"" + n + "\")) (vl-catch-all-apply (read \"" + n + "\") nil))\n";
                    try { doc.SendStringToExecute(cmd, true, false, false); }
                    catch (Exception ex) { FdclSession.Log(Tag + "DelayedInvoke 执行失败 " + n + "：" + ex.Message); }
                }
            }
            catch (Exception ex)
            {
                FdclSession.Log(Tag + "DelayedInvoke 空闲泵异常（已拦下）：" + ex.Message);
            }
        }

        // ============================================================
        //  CAD 图形操作：块 / 外部参照
        // ============================================================

        /// <summary>(dcl-GetBlockSize BlockName) → (Width Height) 整数；块不存在返回 nil。</summary>
        [LispFunction("dcl-GetBlockSize")]
        [LispFunction("dcl_GetBlockSize")]
        public static ResultBuffer GetBlockSize(ResultBuffer args)
        {
            return Guard("dcl-GetBlockSize", delegate
            {
                var rd = new OdclArgs(args);
                string name = AsText(rd.Next());
                if (string.IsNullOrEmpty(name)) return Lisp.ToNil();
                name = name.Trim();
                Document doc = Doc();
                if (doc == null) return Lisp.ToNil();
                try
                {
                    Database db = doc.Database;
                    double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                    bool any = false;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        if (!bt.Has(name)) { tr.Commit(); return Lisp.ToNil(); }
                        var rec = tr.GetObject(bt[name], OpenMode.ForRead) as CadBlockTableRecord;
                        if (rec == null) { tr.Commit(); return Lisp.ToNil(); }
                        foreach (ObjectId id in rec)
                        {
                            var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                            if (ent == null) continue;
                            try
                            {
                                var ext = ent.GeometricExtents;   // Extents3d 是平台私有类型，用 var 避免别名
                                if (ext.MinPoint.X < minX) minX = ext.MinPoint.X;
                                if (ext.MinPoint.Y < minY) minY = ext.MinPoint.Y;
                                if (ext.MaxPoint.X > maxX) maxX = ext.MaxPoint.X;
                                if (ext.MaxPoint.Y > maxY) maxY = ext.MaxPoint.Y;
                                any = true;
                            }
                            catch { }
                        }
                        tr.Commit();
                    }
                    if (!any) return Lisp.ToNil();
                    int w = (int)Math.Round(maxX - minX);
                    int h = (int)Math.Round(maxY - minY);
                    return Lisp.ToNestedList(new object[] { w, h });
                }
                catch (Exception ex)
                {
                    FdclSession.Log(Tag + "GetBlockSize 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
            });
        }

        private static bool BlockNameTaken(Database db, string blockName)
        {
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                bool exists = bt.Has(blockName);
                tr.Commit();
                return exists;
            }
        }

        private static bool ValidNewBlockName(string blockName)
        {
            if (string.IsNullOrEmpty(blockName)) return false;
            if (blockName[0] == '*') return false;   // 布局/匿名块保留名
            return true;
        }

        /// <summary>(dcl-AttachXref DwgFilePath {BlockName} {InsertionPoint} {Rotation}) → T / nil。</summary>
        [LispFunction("dcl-AttachXref")]
        [LispFunction("dcl_AttachXref")]
        public static ResultBuffer AttachXref(ResultBuffer args)
        {
            return Guard("dcl-AttachXref", delegate
            {
                var rd = new OdclArgs(args);
                string path = AsText(rd.Next());
                if (string.IsNullOrEmpty(path)) return Lisp.ToNil();
                string blockName = rd.More ? AsText(rd.Next()) : null;
                double x = 0, y = 0, z = 0;
                if (rd.More) { double px, py, pz; if (AsPoint(rd.Next(), out px, out py, out pz)) { x = px; y = py; z = pz; } }
                double rotation = rd.More ? AsDouble(rd.Next(), 0.0) : 0.0;
                Document doc = Doc();
                if (doc == null) return Lisp.ToNil();
                try
                {
                    string full = Path.GetFullPath(path.Trim());
                    if (!File.Exists(full))
                    {
                        FdclSession.Log(Tag + "AttachXref 找不到文件：" + full);
                        return Lisp.ToNil();
                    }
                    if (string.IsNullOrEmpty(blockName)) blockName = Path.GetFileNameWithoutExtension(full);
                    if (!ValidNewBlockName(blockName)) return Lisp.ToNil();
                    Database db = doc.Database;
                    if (BlockNameTaken(db, blockName)) return Lisp.ToNil();
                    ObjectId xrefId = db.AttachXref(full, blockName);
                    if (xrefId.IsNull) return Lisp.ToNil();
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var br = new CadBlockReference(new CadPoint3d(x, y, z), xrefId);
                        if (Math.Abs(rotation) > 1e-12) br.Rotation = rotation;
                        var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        var ms = (CadBlockTableRecord)tr.GetObject(bt[CadBlockTableRecord.ModelSpace], OpenMode.ForWrite);
                        ms.AppendEntity(br);
                        tr.AddNewlyCreatedDBObject(br, true);
                        tr.Commit();
                    }
                    return Lisp.ToT();
                }
                catch (Exception ex)
                {
                    FdclSession.Log(Tag + "AttachXref 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
            });
        }

        /// <summary>(dcl-InsertBlock DwgFilePath {InsertionPoint} {Rotation} {BlockName}) → T / nil。</summary>
        [LispFunction("dcl-InsertBlock")]
        [LispFunction("dcl_InsertBlock")]
        public static ResultBuffer InsertBlock(ResultBuffer args)
        {
            return Guard("dcl-InsertBlock", delegate
            {
                var rd = new OdclArgs(args);
                string path = AsText(rd.Next());
                if (string.IsNullOrEmpty(path)) return Lisp.ToNil();
                double x = 0, y = 0, z = 0;
                if (rd.More) { double px, py, pz; if (AsPoint(rd.Next(), out px, out py, out pz)) { x = px; y = py; z = pz; } }
                double rotation = rd.More ? AsDouble(rd.Next(), 0.0) : 0.0;
                string blockName = rd.More ? AsText(rd.Next()) : null;
                Document doc = Doc();
                if (doc == null) return Lisp.ToNil();
                try
                {
                    string full = Path.GetFullPath(path.Trim());
                    if (!File.Exists(full))
                    {
                        FdclSession.Log(Tag + "InsertBlock 找不到文件：" + full);
                        return Lisp.ToNil();
                    }
                    if (string.IsNullOrEmpty(blockName)) blockName = Path.GetFileNameWithoutExtension(full);
                    if (!ValidNewBlockName(blockName)) return Lisp.ToNil();
                    Database db = doc.Database;
                    // 当前图形已有同名块：直接复用（与 INSERT 命令语义一致）
                    ObjectId blockId = ObjectId.Null;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        if (bt.Has(blockName)) blockId = bt[blockName];
                        else
                        {
                            using (Database src = new Database(false, false))
                            {
                                src.ReadDwgFile(full, FileOpenMode.OpenForReadAndAllShare, true, null);
                                blockId = db.Insert(blockName, src, false);
                            }
                        }
                        if (!blockId.IsNull)
                        {
                            var br = new CadBlockReference(new CadPoint3d(x, y, z), blockId);
                            if (Math.Abs(rotation) > 1e-12) br.Rotation = rotation;
                            var space = (CadBlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);
                            space.AppendEntity(br);
                            tr.AddNewlyCreatedDBObject(br, true);
                        }
                        tr.Commit();
                    }
                    return blockId.IsNull ? Lisp.ToNil() : Lisp.ToT();
                }
                catch (Exception ex)
                {
                    FdclSession.Log(Tag + "InsertBlock 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
            });
        }

        // ============================================================
        //  线型 / 线宽选择
        // ============================================================

        /// <summary>(dcl-SelectLineType {AllowMetaTypes}) → 线型名字符串；取消返回 nil。</summary>
        [LispFunction("dcl-SelectLineType")]
        [LispFunction("dcl_SelectLineType")]
        public static ResultBuffer SelectLineType(ResultBuffer args)
        {
            return Guard("dcl-SelectLineType", delegate
            {
                var rd = new OdclArgs(args);
                bool allowMeta = rd.More ? AsBool(rd.Next(), true) : true;
                Document doc = Doc();
                if (doc == null) return Lisp.ToNil();
                var items = new List<string>();
                var values = new List<string>();
                if (allowMeta)
                {
                    items.Add("ByLayer"); values.Add("ByLayer");
                    items.Add("ByBlock"); values.Add("ByBlock");
                }
                try
                {
                    using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                    {
                        var lt = (CadLinetypeTable)tr.GetObject(doc.Database.LinetypeTableId, OpenMode.ForRead);
                        foreach (ObjectId id in lt)
                        {
                            var rec = tr.GetObject(id, OpenMode.ForRead) as CadLinetypeTableRecord;
                            if (rec == null) continue;
                            string name = rec.Name;
                            if (string.IsNullOrEmpty(name)) continue;
                            if (string.Equals(name, "ByLayer", StringComparison.OrdinalIgnoreCase)
                                || string.Equals(name, "ByBlock", StringComparison.OrdinalIgnoreCase)) continue;
                            items.Add(name);
                            values.Add(name);
                        }
                        tr.Commit();
                    }
                }
                catch (Exception ex)
                {
                    FdclSession.Log(Tag + "SelectLineType 读线型表失败：" + ex.Message);
                    return Lisp.ToNil();
                }
                if (items.Count == 0) return Lisp.ToNil();
                int picked = PickIndex("选择线型", items, 0);
                if (picked < 0 || picked >= values.Count) return Lisp.ToNil();
                return Lisp.ToStr(values[picked]);
            });
        }

        private static readonly int[] LineWeights =
        {
            -3, -2, -1,
            0, 5, 9, 13, 15, 18, 20, 25, 30, 35, 40, 50, 53, 60, 70, 80, 90, 100, 106, 120, 140, 158, 200, 211
        };

        private static string LineWeightLabel(int w)
        {
            switch (w)
            {
                case -3: return "Default";
                case -2: return "ByBlock";
                case -1: return "ByLayer";
                default: return (w / 100.0).ToString("0.00", CultureInfo.InvariantCulture) + " mm";
            }
        }

        /// <summary>(dcl-SelectLineWeight {DefaultLineWeight} {AllowMetaTypes}) → 线宽整数；取消返回 nil。</summary>
        [LispFunction("dcl-SelectLineWeight")]
        [LispFunction("dcl_SelectLineWeight")]
        public static ResultBuffer SelectLineWeight(ResultBuffer args)
        {
            return Guard("dcl-SelectLineWeight", delegate
            {
                var rd = new OdclArgs(args);
                int def = rd.More ? AsInt(rd.Next(), -3) : -3;
                bool allowMeta = rd.More ? AsBool(rd.Next(), true) : true;
                var items = new List<string>();
                var values = new List<int>();
                foreach (int w in LineWeights)
                {
                    if (!allowMeta && w < 0) continue;
                    items.Add(LineWeightLabel(w));
                    values.Add(w);
                }
                int initial = values.IndexOf(def);
                if (initial < 0) initial = 0;
                int picked = PickIndex("选择线宽", items, initial);
                if (picked < 0 || picked >= values.Count) return Lisp.ToNil();
                return Lisp.ToInt(values[picked]);
            });
        }

        /// <summary>CAD 主线程上的轻量列表选择框（WinForms，和 getfiled 同级），返回下标，取消返回 -1。</summary>
        private static int PickIndex(string title, IList<string> items, int initial)
        {
            try
            {
                using (var f = new System.Windows.Forms.Form())
                {
                    f.Text = title ?? string.Empty;
                    f.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
                    f.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
                    f.MaximizeBox = false;
                    f.MinimizeBox = false;
                    f.ShowInTaskbar = false;
                    f.TopMost = true;
                    f.ClientSize = new System.Drawing.Size(320, 380);
                    try { f.Font = new System.Drawing.Font("Microsoft YaHei UI", 9f); } catch { }

                    var lb = new System.Windows.Forms.ListBox
                    {
                        Dock = System.Windows.Forms.DockStyle.Fill,
                        IntegralHeight = false
                    };
                    foreach (string s in items) lb.Items.Add(s);
                    if (initial >= 0 && initial < lb.Items.Count) lb.SelectedIndex = initial;

                    var pnl = new System.Windows.Forms.Panel { Dock = System.Windows.Forms.DockStyle.Bottom, Height = 46 };
                    var ok = new System.Windows.Forms.Button
                    {
                        Text = "确定",
                        DialogResult = System.Windows.Forms.DialogResult.OK,
                        Size = new System.Drawing.Size(88, 30),
                        Location = new System.Drawing.Point(320 - 204, 8)
                    };
                    var cancel = new System.Windows.Forms.Button
                    {
                        Text = "取消",
                        DialogResult = System.Windows.Forms.DialogResult.Cancel,
                        Size = new System.Drawing.Size(88, 30),
                        Location = new System.Drawing.Point(320 - 106, 8)
                    };
                    pnl.Controls.Add(ok);
                    pnl.Controls.Add(cancel);
                    f.Controls.Add(lb);
                    f.Controls.Add(pnl);
                    f.AcceptButton = ok;
                    f.CancelButton = cancel;
                    lb.DoubleClick += delegate
                    {
                        if (lb.SelectedIndex >= 0)
                        {
                            f.DialogResult = System.Windows.Forms.DialogResult.OK;
                            f.Close();
                        }
                    };
                    f.Shown += delegate { try { lb.Focus(); } catch { } };
                    return f.ShowDialog() == System.Windows.Forms.DialogResult.OK ? lb.SelectedIndex : -1;
                }
            }
            catch (Exception ex)
            {
                FdclSession.Log(Tag + "选择框失败：" + ex.Message);
                return -1;
            }
        }

        // ============================================================
        //  Win32
        // ============================================================

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        private const uint MB_OK = 0x00000000;
        private const uint MB_OKCANCEL = 0x00000001;
        private const uint MB_ABORTRETRYIGNORE = 0x00000002;
        private const uint MB_YESNOCANCEL = 0x00000003;
        private const uint MB_YESNO = 0x00000004;
        private const uint MB_RETRYCANCEL = 0x00000005;
        private const uint MB_ICONERROR = 0x00000010;
        private const uint MB_ICONQUESTION = 0x00000020;
        private const uint MB_ICONWARNING = 0x00000030;
        private const uint MB_ICONINFORMATION = 0x00000040;
        private const uint MB_DEFBUTTON1 = 0x00000000;
        private const uint MB_DEFBUTTON2 = 0x00000100;
        private const uint MB_DEFBUTTON3 = 0x00000200;
        private const uint MB_SETFOREGROUND = 0x00010000;
        private const uint MB_TOPMOST = 0x00040000;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
        private static extern int MessageBoxNative(IntPtr hWnd, string text, string caption, uint type);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern uint GetSysColor(int nIndex);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("user32.dll", EntryPoint = "GetDeviceCaps")]
        private static extern int GetDeviceCaps(IntPtr hdc, int index);

        // 供自检反射调用的纯函数入口（不经 LISP 栈）
        internal static int TestPixelsToTwips(int px, bool horizontal) { return PixelsToTwips(px, horizontal); }
        internal static int TestTwipsToPixels(int tw, bool horizontal) { return TwipsToPixels(tw, horizontal); }
        internal static bool TestOleColor(object v, out int ole) { return TryOleColor(v, out ole); }
        internal static string TestVersionEx() { return CompatVersionEx; }
        internal static double TestVersion() { return CompatVersion; }
    }
}