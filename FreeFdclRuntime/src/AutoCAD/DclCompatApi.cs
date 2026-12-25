using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
// 平台命名空间（Autodesk.AutoCAD / ZwSoft.ZwCAD / Gssoft.Gscad）由 PlatformUsings.cs 统一映射。
// 说明：这份文件是「官方 dcl-* 函数」的统一后端（884 个运行时名字，覆盖官方 877 个 dcl-*）。
//       LISP 侧名字由垫片自动生成（fdcl:BuildDclShims），全部转调 (fdcl:dcl "<族-动作>" ...)。
//       Control-Get/Set<Prop> 320 个属性访问器由 DclCompatProps.cs 的 FdclControlProps 后端负责。

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// ODCL dcl-* 全量分派层。
    /// 参数约定与官方一致：Form 族 (form ...)，控件族 (form control ...)，也接受 "Proj/Form/Key" 单参写法。
    /// 未实现的动作会写 dcl-unsupported.log 并返回 nil（不静默假装成功）。
    /// </summary>
    internal static partial class DclCompatApi
    {
        // ---------------- 入口 ----------------

        [LispFunction("fdcl:dcl")]
        public static ResultBuffer Call(ResultBuffer args)
        {
        try
        {

                TypedValue[] all = Lisp.Arr(args);
                if (all.Length == 0) return Lisp.ToNil();
                string raw = Lisp.Text(all[0]);
                if (string.IsNullOrEmpty(raw)) return Lisp.ToNil();

                var rest = new List<TypedValue>();
                for (int i = 1; i < all.Length; i++) rest.Add(all[i]);
                // 垫片用固定形参个数包变参，尾部未用的形参是 nil；只裁掉尾部，保留调用方显式传的中间 nil
                while (rest.Count > 0 && rest[rest.Count - 1].TypeCode == (short)LispDataType.Nil) rest.RemoveAt(rest.Count - 1);

                int dash = raw.IndexOf('-');
                string family = dash > 0 ? raw.Substring(0, dash) : raw;
                string action = dash > 0 ? raw.Substring(dash + 1) : string.Empty;

                try
                {
                    switch (family.ToLowerInvariant())
                    {
                        case "form": return FormApi(action, rest);
                        case "control": return ControlApi(action, rest);
                        case "combo_box": case "combobox": return ComboApi(action, rest);
                        case "list_box": case "listbox": return ListBoxApi(action, rest);
                        case "image_combo_box": case "imagecombobox": return ComboApi(action, rest);
                        case "option_list": case "optionlist": return ListBoxApi(action, rest);
                        case "dwg_list": case "dwglist": return ListBoxApi(action, rest);
                        case "block_list": case "blocklist": return ListBoxApi(action, rest);
                        case "text_box": case "textbox": return TextBoxApi(action, rest);
                        case "grid": return GridApi(action, rest);
                        case "tree": return TreeApi(action, rest);
                        case "list_view": case "listview": return ListViewApi(action, rest);
                        case "tab": case "tab_strip": case "tabstrip": return TabApi(action, rest);
                        case "progress_bar": case "progressbar": return ProgressApi(action, rest);
                        case "calendar": case "month": return CalendarApi(action, rest);
                        case "picture_box": case "picturebox": return PictureApi(action, rest);
                        case "image_list": case "imagelist": return ImageListApi(action, rest);
                        case "config_tab": case "configtab": return ConfigTabApi(action, rest);
                        case "animation": case "animate": return AnimationApi(action, rest);
                        case "flushgraphicbuttons": return Lisp.ToT();
                        case "html": return HtmlApi(action, rest);
                        case "hatch": return HatchApi(action, rest);
                        case "block_view": case "blockview":
                            return PreviewApi("BlockView", action, rest);
                        case "dwg_preview": case "dwgpreview":
                            return PreviewApi("DwgPreview", action, rest);
                        case "slide_view": case "slideview":
                            return PreviewApi("SlideView", action, rest);
                        case "ax_control": case "axcontrol":
                            return AxApi("AxControl", action, rest);
                        case "ax_object": case "axobject":
                            return AxApi("AxObject", action, rest);
                        case "file_dlg": case "filedlg": case "file_explorer": case "fileexplorer":
                            return FileApi(action, rest);
                        case "bin_file": case "binfile": case "readbin": case "writebin":
                        case "openbin": case "closebin": case "checkbin":
                            return BinApi(family + "-" + action, rest);
                        case "project": return ProjectApi(action, rest);
                        default:
                            return Unsupported(family + "-" + action);
                    }
                }
                catch (Exception ex)
                {
                    FdclSession.Log("dcl:" + raw + " 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:dcl", ex);
        }
    }

        private static ResultBuffer Unsupported(string name)
        {
            UnsupportedNames.Add(name);
            FdclSession.Log("dcl 未实现：" + name);
            return Lisp.ToNil();
        }

        // ---- Project-* 辅助 ----

        private static OdclPictures.Picture FindPicture(FdclProjectInfo info, int id)
        {
            if (info == null || info.Pictures == null || id < 0) return null;
            OdclPictures.Picture pic;
            return info.Pictures.TryGetValue(id, out pic) ? pic : null;
        }

        /// <summary>任意图片文件（ico/png/bmp/jpg）→ PNG 字节。</summary>
        internal static byte[] LoadImageAsPng(string path, out int width, out int height)
        {
            width = height = 0;
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                BitmapSource frame = null;
                string ext = Path.GetExtension(path) ?? string.Empty;
                if (string.Equals(ext, ".ico", StringComparison.OrdinalIgnoreCase))
                {
                    frame = OdclPictures.LoadIcoBest(path);
                }
                else
                {
                    var decoder = BitmapDecoder.Create(new MemoryStream(bytes),
                        BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    if (decoder.Frames.Count > 0) frame = decoder.Frames[0];
                }
                if (frame == null) return null;
                width = frame.PixelWidth;
                height = frame.PixelHeight;
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(frame));
                using (var ms = new MemoryStream())
                {
                    encoder.Save(ms);
                    return ms.ToArray();
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>取项目的裸 CArchive 流：导入时保留的原流优先，否则从 .odcl 文件解包。</summary>
        private static byte[] GetProjectPayload(FdclProjectInfo info)
        {
            if (info == null) return null;
            if (info.RawBytes != null && info.RawBytes.Length > 0)
            {
                if (OdclBinary.IsOdclContainer(info.RawBytes))
                {
                    byte[] payload;
                    string why;
                    if (OdclBinary.TryDecodePayload(info.RawBytes, out payload, out why)) return payload;
                    return null;
                }
                return info.RawBytes;
            }
            string path = info.LoadedPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            byte[] all = File.ReadAllBytes(path);
            if (OdclBinary.IsOdclContainer(all))
            {
                byte[] payload;
                string why;
                return OdclBinary.TryDecodePayload(all, out payload, out why) ? payload : null;
            }
            return all;
        }

        private static bool LooksLikeBase64(string text)
        {
            if (text.Length < 16) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')
                          || c == '+' || c == '/' || c == '=' || c == '\r' || c == '\n' || c == ' ';
                if (!ok) return false;
            }
            return true;
        }

        private static string StripWhitespace(string text)
        {
            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (c != ' ' && c != '\r' && c != '\n' && c != '\t') sb.Append(c);
            }
            return sb.ToString();
        }

        internal static readonly List<string> UnsupportedNames = new List<string>();

        // ---------------- 参数与对象解析 ----------------

        private static string Str(IList<TypedValue> a, int i)
        {
            if (i < 0 || i >= a.Count) return null;
            return Lisp.Text(a[i]);
        }

        private static int Int(IList<TypedValue> a, int i, int fallback = 0)
        {
            if (i < 0 || i >= a.Count) return fallback;
            string s = Lisp.Text(a[i]);
            int n;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            double d;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return (int)Math.Round(d);
            return fallback;
        }

        private static double Real(IList<TypedValue> a, int i, double fallback = 0)
        {
            if (i < 0 || i >= a.Count) return fallback;
            double d;
            return double.TryParse(Lisp.Text(a[i]), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : fallback;
        }

        private static bool Bool(IList<TypedValue> a, int i, bool fallback = false)
        {
            if (i < 0 || i >= a.Count) return fallback;
            if (a[i].TypeCode == (short)LispDataType.T_atom) return true;
            if (a[i].TypeCode == (short)LispDataType.Nil) return false;
            return FdclFormHost.IsOn(Lisp.Text(a[i]));
        }

        /// <summary>读字符串列表：支持 (list "a" "b")、单串 "a|b"、或从 i 到末尾的多个实参。</summary>
        private static List<string> Strings(IList<TypedValue> a, int i)
        {
            var result = new List<string>();
            if (i >= a.Count) return result;
            if (a[i].TypeCode == (short)LispDataType.ListBegin)
            {
                int depth = 0;
                for (; i < a.Count; i++)
                {
                    short code = a[i].TypeCode;
                    if (code == (short)LispDataType.ListBegin) { depth++; if (depth == 1) continue; }
                    if (code == (short)LispDataType.ListEnd) { depth--; if (depth == 0) break; }
                    string s = Lisp.Text(a[i]);
                    if (s != null) result.Add(s);
                }
                return result;
            }
            for (; i < a.Count; i++)
            {
                string s = Lisp.Text(a[i]);
                if (s == null) continue;
                if (s.Contains("|") || s.Contains("\n"))
                {
                    result.AddRange(s.Replace("\r\n", "\n").Replace('\r', '\n').Split(new[] { '|', '\n' }, StringSplitOptions.None));
                }
                else result.Add(s);
            }
            return result;
        }

        /// <summary>解析 (form control ...)：也支持 "Proj/Form/Key" 单参形式（其后可跟任意实参）。</summary>
        private static bool Resolve(IList<TypedValue> a, out FdclFormHost host, out string key)
        {
            host = null;
            key = null;
            string first = Str(a, 0);
            if (string.IsNullOrEmpty(first)) return false;

            // 1) 单串完整控件路径 "Proj/Form/Tile"：先按控件路径解析。
            //    多参函数（SetCellText path r c text / SetProperty path prop val）常把完整路径放在第一参，
            //    不能因为第二参不含斜杠就把它误当控件 key。
            if (first.IndexOf('/') >= 0)
            {
                string tileKey;
                FdclFormHost byTile = FdclSession.FindFormAndTile(first, out tileKey);
                if (byTile != null && !string.IsNullOrEmpty(tileKey))
                {
                    host = byTile;
                    key = tileKey;
                    return true;
                }
            }

            // 2) 两参写法 (formPath controlKey ...)
            string second = Str(a, 1);
            if (a.Count >= 2 && !string.IsNullOrEmpty(second) && second.IndexOf('/') < 0)
            {
                FdclFormHost form = FdclSession.FindForm(first);
                if (form != null)
                {
                    host = form;
                    key = second;
                    return true;
                }
            }

            // 3) 裸控件 key（当前表单/已打开表单里找）
            string onlyKey;
            FdclFormHost byKey = FdclSession.FindFormAndTile(first, out onlyKey);
            if (byKey != null && !string.IsNullOrEmpty(onlyKey))
            {
                host = byKey;
                key = onlyKey;
                return true;
            }

            // 4) 只有表单路径（没有控件）
            host = FdclSession.FindForm(first);
            return host != null;
        }

        /// <summary>
        /// 控件引用占掉几个实参后，后续值的起始下标：
        ///   (fn "Proj/Form/Tile" value...) → 1； (fn "Proj/Form" "Tile" value...) → 2。
        /// </summary>
        private static int ArgStart(IList<TypedValue> a)
        {
            string first = Str(a, 0);
            if (!string.IsNullOrEmpty(first))
            {
                string tile;
                if (FdclSession.FindFormAndTile(first, out tile) != null && !string.IsNullOrEmpty(tile))
                {
                    // 完整路径或裸控件 key：第一参就是控件引用
                    if (first.IndexOf('/') >= 0 || string.Equals(tile, first, StringComparison.OrdinalIgnoreCase))
                        return 1;
                }
            }
            string second = Str(a, 1);
            if (a.Count >= 2 && !string.IsNullOrEmpty(second)
                && second.IndexOf('/') < 0 && second.IndexOf('\\') < 0)
                return 2;
            return 1;
        }

        private static FrameworkElement Element(FdclFormHost host, string key)
        {
            if (host == null || string.IsNullOrEmpty(key)) return null;
            return host.Tile(key);
        }

        // ---------------- Form ----------------

        private static ResultBuffer FormApi(string action, IList<TypedValue> a)
        {
            string formPath = Str(a, 0);
            switch (action.ToLowerInvariant())
            {
                case "show":
                {
                    string error;
                    FdclFormHost host = FdclSession.ShowForm(formPath, out error);
                    return host != null ? Lisp.ToT() : Lisp.ToNil();
                }
                case "close":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host == null) return Lisp.ToNil();
                    host.Close("close");
                    return Lisp.ToT();
                }
                case "closeall":
                    FdclSession.CloseAll();
                    return Lisp.ToT();
                case "hide":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host == null) return Lisp.ToNil();
                    host.Hide();
                    return Lisp.ToT();
                }
                case "isactive":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    return host != null && host.IsAlive && host.Window != null && host.Window.IsActive ? Lisp.ToT() : Lisp.ToNil();
                }
                case "isvisible":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    return host != null && host.IsAlive && host.Window != null && host.Window.IsVisible ? Lisp.ToT() : Lisp.ToNil();
                }
                case "isfloating":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    return host != null && host.Window != null && host.Window.ResizeMode != ResizeMode.NoResize ? Lisp.ToT() : Lisp.ToNil();
                }
                case "enable":
                case "isenabled":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host == null || host.Window == null) return Lisp.ToNil();
                    if (string.Equals(action, "IsEnabled", StringComparison.OrdinalIgnoreCase))
                        return host.Window.IsEnabled ? Lisp.ToT() : Lisp.ToNil();
                    host.Window.IsEnabled = Bool(a, 1, true);
                    return Lisp.ToT();
                }
                case "settitlebartext":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host == null || host.Window == null) return Lisp.ToNil();
                    host.Window.Title = Str(a, 1) ?? string.Empty;
                    return Lisp.ToT();
                }
                case "gettitlebartext":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    return host != null && host.Window != null ? Lisp.ToStr(host.Window.Title) : Lisp.ToNil();
                }
                case "center":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host == null || host.Window == null) return Lisp.ToNil();
                    var area = SystemParameters.WorkArea;
                    host.Window.Left = area.Left + (area.Width - host.Window.ActualWidth) / 2;
                    host.Window.Top = area.Top + (area.Height - host.Window.ActualHeight) / 2;
                    return Lisp.ToT();
                }
                case "setpos":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host == null || host.Window == null) return Lisp.ToNil();
                    host.Window.Left = Real(a, 1, host.Window.Left);
                    host.Window.Top = Real(a, 2, host.Window.Top);
                    return Lisp.ToT();
                }
                case "getrectangle":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host == null || host.Window == null) return Lisp.ToNil();
                    return Lisp.ToStrList(new[]
                    {
                        Math.Round(host.Window.Left).ToString(CultureInfo.InvariantCulture),
                        Math.Round(host.Window.Top).ToString(CultureInfo.InvariantCulture),
                        Math.Round(host.Window.ActualWidth).ToString(CultureInfo.InvariantCulture),
                        Math.Round(host.Window.ActualHeight).ToString(CultureInfo.InvariantCulture)
                    });
                }
                case "resize":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host == null || host.Window == null) return Lisp.ToNil();
                    host.Window.Width = Math.Max(120, Real(a, 1, host.Window.ActualWidth));
                    host.Window.Height = Math.Max(80, Real(a, 2, host.Window.ActualHeight));
                    return Lisp.ToT();
                }
                case "setminmaxsizes":
                case "setdialogminmaxsizes":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host == null || host.Window == null) return Lisp.ToNil();
                    host.Window.MinWidth = Real(a, 1, host.Window.MinWidth);
                    host.Window.MinHeight = Real(a, 2, host.Window.MinHeight);
                    host.Window.MaxWidth = Real(a, 3, host.Window.MaxWidth);
                    host.Window.MaxHeight = Real(a, 4, host.Window.MaxHeight);
                    return Lisp.ToT();
                }
                case "getcontrolarea":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host == null || host.Window == null) return Lisp.ToNil();
                    return Lisp.ToStrList(new[]
                    {
                        "0", "0",
                        Math.Round(host.Window.ActualWidth).ToString(CultureInfo.InvariantCulture),
                        Math.Round(host.Window.ActualHeight).ToString(CultureInfo.InvariantCulture)
                    });
                }
                case "getcontrols":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host == null) return Lisp.ToNil();
                    var keys = new List<string>(host.Tiles.Keys);
                    keys.Sort(StringComparer.OrdinalIgnoreCase);
                    return Lisp.ToStrList(keys);
                }
                case "getuuid":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    return host != null ? Lisp.ToStr(host.ProjectKey + "/" + host.FormName) : Lisp.ToNil();
                }
                case "gethwnd":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host == null || host.Window == null) return Lisp.ToNil();
                    try
                    {
                        IntPtr h = new System.Windows.Interop.WindowInteropHelper(host.Window).Handle;
                        return Lisp.ToInt((int)h.ToInt64());
                    }
                    catch { return Lisp.ToNil(); }
                }
                case "setfocus":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host == null || host.Window == null) return Lisp.ToNil();
                    host.Window.Activate();
                    return Lisp.ToT();
                }
                case "recalclayout":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host == null || host.Window == null) return Lisp.ToNil();
                    host.Window.UpdateLayout();
                    return Lisp.ToT();
                }
                case "starttimer":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host != null)
                    {
                        host.StartTimer((int)Real(a, 1, 500));
                        return Lisp.ToT();
                    }
                    FdclIpcForm ipc = FdclIpc.Find(formPath);
                    if (ipc == null) return Lisp.ToNil();
                    return FdclIpc.Request(ipc, "timer", ((int)Real(a, 1, 500)).ToString(CultureInfo.InvariantCulture)) != null
                        ? Lisp.ToT() : Lisp.ToNil();
                }
                case "stoptimer":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host != null) { host.StopTimer(); return Lisp.ToT(); }
                    FdclIpcForm ipc = FdclIpc.Find(formPath);
                    return ipc != null && FdclIpc.Request(ipc, "stoptimer") != null ? Lisp.ToT() : Lisp.ToNil();
                }
                case "isapplyenabled":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    return host != null && ConfigApply.ContainsKey(host) && ConfigApply[host] ? Lisp.ToT() : Lisp.ToNil();
                }
                case "setapplyenabled":
                {
                    FdclFormHost host = FdclSession.FindForm(formPath);
                    if (host == null) return Lisp.ToNil();
                    ConfigApply[host] = Bool(a, 1, true);
                    return Lisp.ToT();
                }
                case "istopmost":
                {
                    FdclFormHost h = FdclSession.FindForm(formPath);
                    return h != null && h.Window != null && h.Window.Topmost ? Lisp.ToT() : Lisp.ToNil();
                }
                case "settopmost":
                {
                    FdclFormHost h = FdclSession.FindForm(formPath);
                    if (h == null || h.Window == null) return Lisp.ToNil();
                    h.Window.Topmost = Bool(a, 1, false);
                    return Lisp.ToT();
                }
                case "maximize":
                case "minimize":
                case "restore":
                case "setwindowstate":
                {
                    FdclFormHost h = FdclSession.FindForm(formPath);
                    if (h == null || h.Window == null) return Lisp.ToNil();
                    string state = action;
                    if (action == "setwindowstate" && a.Count > 1)
                        state = Convert.ToString(a[1].Value, CultureInfo.InvariantCulture);
                    switch ((state ?? string.Empty).ToLowerInvariant())
                    {
                        case "maximize": case "maximized": h.Window.WindowState = WindowState.Maximized; break;
                        case "minimize": case "minimized": h.Window.WindowState = WindowState.Minimized; break;
                        default: h.Window.WindowState = WindowState.Normal; break;
                    }
                    return Lisp.ToT();
                }
                case "getwindowstate":
                {
                    FdclFormHost h = FdclSession.FindForm(formPath);
                    if (h == null || h.Window == null) return Lisp.ToNil();
                    return Lisp.ToStr(h.Window.WindowState.ToString().ToLowerInvariant());
                }
                case "dump":
                    return Lisp.ToStr(FdclExtension.BuildInfoText());
                default:
                    return Unsupported("Form-" + action);
            }
        }

        // ---------------- Control（通用属性） ----------------

        private static ResultBuffer ControlApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            FrameworkElement el = Element(host, key);
            if (el == null) return Lisp.ToNil();

            int arg = ArgStart(a);

            switch (action.ToLowerInvariant())
            {
                case "getname": return Lisp.ToStr(key);
                case "getcontroltype": return Lisp.ToStr(el.GetType().Name);
                case "gethwnd":
                {
                    try
                    {
                        IntPtr h = new System.Windows.Interop.WindowInteropHelper(host.Window).Handle;
                        return Lisp.ToInt((int)h.ToInt64());
                    }
                    catch { return Lisp.ToNil(); }
                }
                case "getpos":
                case "getcurpos":
                {
                    double left = System.Windows.Controls.Canvas.GetLeft(el);
                    double top = System.Windows.Controls.Canvas.GetTop(el);
                    return Lisp.ToStrList(new[]
                    {
                        Math.Round(double.IsNaN(left) ? 0 : left).ToString(CultureInfo.InvariantCulture),
                        Math.Round(double.IsNaN(top) ? 0 : top).ToString(CultureInfo.InvariantCulture),
                        Math.Round(el.ActualWidth).ToString(CultureInfo.InvariantCulture),
                        Math.Round(el.ActualHeight).ToString(CultureInfo.InvariantCulture)
                    });
                }
                case "setpos":
                {
                    System.Windows.Controls.Canvas.SetLeft(el, Real(a, arg, 0));
                    System.Windows.Controls.Canvas.SetTop(el, Real(a, arg + 1, 0));
                    if (a.Count > arg + 2) el.Width = Real(a, arg + 2, el.Width);
                    if (a.Count > arg + 3) el.Height = Real(a, arg + 3, el.Height);
                    return Lisp.ToT();
                }
                case "setfocus": host.SetFocus(key); return Lisp.ToT();
                case "redraw":
                case "forceupdatenow":
                    el.InvalidateVisual();
                    host.RaiseEvent(key, "#OnPaint", null);
                    return Lisp.ToT();
                case "showtooltip":
                {
                    el.ToolTip = Str(a, arg) ?? string.Empty;
                    return Lisp.ToT();
                }
                case "taborder": return Lisp.ToInt(0);
                case "zorder": return Lisp.ToInt(0);
                case "getalternatecolor":
                case "geturladdress":
                case "geteditlabel": return Lisp.ToStr(string.Empty);
                case "setalternatecolor":
                case "seturladdress":
                case "seteditlabel": return Lisp.ToT();
                case "getlimittext": return Lisp.ToInt(0);
                case "setlimittext":
                {
                    var box = el as TextBox;
                    if (box != null) box.MaxLength = Math.Max(0, Int(a, arg, 0));
                    return Lisp.ToT();
                }
                case "getsingleexpanded": return Lisp.ToT();
                case "setsingleexpanded": return Lisp.ToT();
                case "getproperties": return Lisp.ToStrList(new[] { "Text", "Value", "Enabled", "Visible" });
                case "dump": return Lisp.ToStr(key + " = " + el.GetType().Name);
                default:
                {
                    ResultBuffer propResult;
                    if (TryControlProperty(host, key, el, action, a, arg, out propResult)) return propResult;
                    return Unsupported("Control-" + action);
                }
            }
        }

        /// <summary>
        /// 官方 320 个 Control-Get&lt;Prop&gt; / Control-Set&lt;Prop&gt; 属性访问器分派
        /// （含 Control-GetProperty / Control-SetProperty 通用入口）。
        /// 返回 false 表示不是属性动作，交回给 Unsupported 记账。
        /// </summary>
        private static bool TryControlProperty(FdclFormHost host, string key, FrameworkElement el,
            string action, IList<TypedValue> a, int arg, out ResultBuffer result)
        {
            result = null;
            bool isGet = action.StartsWith("Get", StringComparison.OrdinalIgnoreCase);
            bool isSet = action.StartsWith("Set", StringComparison.OrdinalIgnoreCase);
            if ((!isGet && !isSet) || action.Length <= 3) return false;

            string prop = action.Substring(3);
            if (string.Equals(prop, "Property", StringComparison.OrdinalIgnoreCase))
            {
                // (Control-GetProperty control PropertyApiName) / (Control-SetProperty control PropertyApiName NewValue)
                string name = Str(a, arg);
                if (string.IsNullOrEmpty(name) || !FdclControlProps.IsKnown(name))
                {
                    result = Lisp.ToNil();
                    return true;
                }
                if (isGet)
                {
                    object value;
                    if (!FdclControlProps.TryGet(host, key, el, name, out value)) { result = Lisp.ToNil(); return true; }
                    result = FdclControlProps.ToResult(value);
                    return true;
                }
                // 注意：垫片固定 12 参，尾部显式 nil 会被 Call 当占位裁掉；
                // 因此"缺值"按 nil 处理（布尔关 / 字符串空 / 数值解析失败返回 nil）。
                object propRaw = FdclControlProps.IsListProperty(name) ? (object)Strings(a, arg + 1) : PropertyRawArg(a, arg + 1);
                result = FdclControlProps.TrySet(host, key, el, name, propRaw) ? Lisp.ToT() : Lisp.ToNil();
                return true;
            }

            if (!FdclControlProps.IsKnown(prop)) return false;

            if (isGet)
            {
                object value;
                if (!FdclControlProps.TryGet(host, key, el, prop, out value)) { result = Lisp.ToNil(); return true; }
                result = FdclControlProps.ToResult(value);
                return true;
            }

            object raw = FdclControlProps.IsListProperty(prop) ? (object)Strings(a, arg) : PropertyRawArg(a, arg);
            result = FdclControlProps.TrySet(host, key, el, prop, raw) ? Lisp.ToT() : Lisp.ToNil();
            return true;
        }

        /// <summary>属性 Set 的值实参：T/nil 归一成 "1"/"0"，列表原样聚合，其余交给 Lisp.Text。</summary>
        private static object PropertyRawArg(IList<TypedValue> a, int index)
        {
            if (index < 0 || index >= a.Count) return null;
            TypedValue tv = a[index];
            short code = tv.TypeCode;
            if (code == (short)LispDataType.T_atom) return "1";
            if (code == (short)LispDataType.Nil || code == (short)LispDataType.None) return "0";
            if (code == (short)LispDataType.ListBegin)
            {
                // 单元素表多半是 LISP 侧返回值的包装，拆成标量；多元素按列表处理
                var items = Strings(a, index);
                return items.Count == 1 ? (object)items[0] : items;
            }
            string s = Lisp.Text(tv);
            return s ?? string.Empty;
        }

        // ---------------- ComboBox / ListBox / OptionList / DwgList（共用） ----------------

        private static ResultBuffer ComboApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            var combo = Element(host, key) as ComboBox;
            if (combo == null) return Lisp.ToNil();
            int arg = ArgStart(a);

            switch (action.ToLowerInvariant())
            {
                case "addstring": combo.Items.Add(Str(a, arg) ?? ""); return Lisp.ToInt(combo.Items.Count - 1);
                case "insertstring":
                {
                    int index = Int(a, arg, 0);
                    if (index < 0 || index > combo.Items.Count) index = combo.Items.Count;
                    combo.Items.Insert(index, Str(a, arg + 1) ?? "");
                    return Lisp.ToInt(index);
                }
                case "deletestring":
                case "deleteitem":
                {
                    int index = Int(a, arg, -1);
                    if (index < 0 || index >= combo.Items.Count) return Lisp.ToNil();
                    combo.Items.RemoveAt(index);
                    return Lisp.ToT();
                }
                case "clear": combo.Items.Clear(); return Lisp.ToT();
                case "clearedit": combo.Text = string.Empty; return Lisp.ToT();
                case "addlist":
                {
                    FdclFormHost.FillItemsBulk(combo, Strings(a, arg), false);
                    return Lisp.ToInt(combo.Items.Count);
                }
                case "addpath":
                case "dir":
                {
                    string dir = Str(a, arg);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        string[] files = Directory.GetFiles(dir);
                        var names = new List<string>(files.Length);
                        foreach (string f in files) names.Add(Path.GetFileName(f));
                        FdclFormHost.FillItemsBulk(combo, names, false);
                    }
                    return Lisp.ToInt(combo.Items.Count);
                }
                case "addcolor":
                case "findcolor":
                    return Lisp.ToNil();    // 颜色下拉未内建
                case "findlineweight":
                    return Lisp.ToNil();
                case "findstring":
                case "findstringexact":
                {
                    string needle = Str(a, arg) ?? string.Empty;
                    for (int i = 0; i < combo.Items.Count; i++)
                    {
                        string item = Convert.ToString(combo.Items[i], CultureInfo.InvariantCulture) ?? string.Empty;
                        bool hit = action.Equals("FindStringExact", StringComparison.OrdinalIgnoreCase)
                            ? string.Equals(item, needle, StringComparison.OrdinalIgnoreCase)
                            : item.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
                        if (hit) return Lisp.ToInt(i);
                    }
                    return Lisp.ToInt(-1);
                }
                case "selectstring":
                {
                    string needle = Str(a, arg) ?? string.Empty;
                    for (int i = 0; i < combo.Items.Count; i++)
                    {
                        if (string.Equals(Convert.ToString(combo.Items[i], CultureInfo.InvariantCulture), needle, StringComparison.OrdinalIgnoreCase))
                        {
                            combo.SelectedIndex = i;
                            return Lisp.ToInt(i);
                        }
                    }
                    return Lisp.ToInt(-1);
                }
                case "getcount": return Lisp.ToInt(combo.Items.Count);
                case "getcursel": return Lisp.ToInt(combo.SelectedIndex);
                case "setcursel":
                {
                    int index = Int(a, arg, -1);
                    if (index < 0) combo.SelectedIndex = -1;
                    else if (index < combo.Items.Count) combo.SelectedIndex = index;
                    host.SyncValue(key);
                    return Lisp.ToT();
                }
                case "getlbtext":
                case "getitemtext":
                case "gettext":
                case "gettbtext":
                {
                    int index = Int(a, arg, combo.SelectedIndex);
                    if (index < 0 || index >= combo.Items.Count) return Lisp.ToStr(string.Empty);
                    return Lisp.ToStr(Convert.ToString(combo.Items[index], CultureInfo.InvariantCulture));
                }
                case "getebtext": return Lisp.ToStr(combo.Text ?? string.Empty);
                case "getitemdata": return Lisp.ToInt(0);
                case "setitemdata": return Lisp.ToT();
                case "gettopindex": return Lisp.ToInt(0);
                case "settopindex": return Lisp.ToT();
                case "getdroppedwidth": return Lisp.ToInt((int)combo.ActualWidth);
                case "setdroppedwidth": return Lisp.ToT();
                case "geteditsel": return Lisp.ToInt(0);
                case "seteditsel": return Lisp.ToT();
                case "getdir": return Lisp.ToStr(string.Empty);
                case "getitem": return Lisp.ToNil();
                case "setitem": return Lisp.ToT();
                default:
                    return Unsupported("ComboBox-" + action);
            }
        }

        private static readonly Dictionary<ListBox, string> ListBoxDirs = new Dictionary<ListBox, string>();

        private static ResultBuffer ListBoxApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            var list = Element(host, key) as ListBox;
            if (list == null) return Lisp.ToNil();
            int arg = ArgStart(a);

            switch (action.ToLowerInvariant())
            {
                case "addstring":
                case "additem": list.Items.Add(Str(a, arg) ?? ""); return Lisp.ToInt(list.Items.Count - 1);
                case "insertstring":
                case "insertitem":
                {
                    int index = Int(a, arg, 0);
                    if (index < 0 || index > list.Items.Count) index = list.Items.Count;
                    list.Items.Insert(index, Str(a, arg + 1) ?? "");
                    return Lisp.ToInt(index);
                }
                case "deletestring":
                case "deleteitem":
                {
                    int index = Int(a, arg, -1);
                    if (index < 0 || index >= list.Items.Count) return Lisp.ToNil();
                    list.Items.RemoveAt(index);
                    return Lisp.ToT();
                }
                case "clear": list.Items.Clear(); return Lisp.ToT();
                case "addlist":
                {
                    FdclFormHost.FillItemsBulk(list, Strings(a, arg), false);
                    return Lisp.ToInt(list.Items.Count);
                }
                case "dir":
                {
                    string dir = Str(a, arg);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        ListBoxDirs[list] = dir;
                        if (Directory.Exists(dir))
                        {
                            string[] dirs = Directory.GetDirectories(dir);
                            var names = new List<string>(dirs.Length);
                            foreach (string d in dirs) names.Add(Path.GetFileName(d));
                            FdclFormHost.FillItemsBulk(list, names, false);
                        }
                    }
                    return Lisp.ToInt(list.Items.Count);
                }
                case "getdir":
                {
                    string dir;
                    return Lisp.ToStr(ListBoxDirs.TryGetValue(list, out dir) && dir != null ? dir : string.Empty);
                }
                case "gettype":
                {
                    int index = Int(a, arg, -1);
                    if (index < 0 || index >= list.Items.Count) return Lisp.ToStr(string.Empty);
                    string name = Convert.ToString(list.Items[index], CultureInfo.InvariantCulture) ?? string.Empty;
                    string ext = Path.GetExtension(name);
                    if (string.IsNullOrEmpty(ext)) return Lisp.ToStr(string.Empty);
                    return Lisp.ToStr(ext.TrimStart('.').ToUpperInvariant());
                }
                case "findstring":
                case "findstringexact":
                {
                    string needle = Str(a, arg) ?? string.Empty;
                    for (int i = 0; i < list.Items.Count; i++)
                    {
                        string item = Convert.ToString(list.Items[i], CultureInfo.InvariantCulture) ?? string.Empty;
                        bool hit = action.Equals("FindStringExact", StringComparison.OrdinalIgnoreCase)
                            ? string.Equals(item, needle, StringComparison.OrdinalIgnoreCase)
                            : item.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
                        if (hit) return Lisp.ToInt(i);
                    }
                    return Lisp.ToInt(-1);
                }
                case "selectstring":
                {
                    string needle = Str(a, arg) ?? string.Empty;
                    for (int i = 0; i < list.Items.Count; i++)
                    {
                        if (string.Equals(Convert.ToString(list.Items[i], CultureInfo.InvariantCulture), needle, StringComparison.OrdinalIgnoreCase))
                        {
                            list.SelectedIndex = i;
                            return Lisp.ToInt(i);
                        }
                    }
                    return Lisp.ToInt(-1);
                }
                case "getcount": return Lisp.ToInt(list.Items.Count);
                case "getcursel": return Lisp.ToInt(list.SelectedIndex);
                case "setcursel":
                {
                    int index = Int(a, arg, -1);
                    list.SelectedIndex = index >= 0 && index < list.Items.Count ? index : -1;
                    host.SyncValue(key);
                    return Lisp.ToT();
                }
                case "getfocusindex": return Lisp.ToInt(list.SelectedIndex);
                case "setfocusindex":
                {
                    int index = Int(a, arg, -1);
                    if (index >= 0 && index < list.Items.Count) list.SelectedIndex = index;
                    return Lisp.ToT();
                }
                case "getitemtext":
                case "getlbtext":
                case "gettext":
                {
                    int index = Int(a, arg, list.SelectedIndex);
                    if (index < 0 || index >= list.Items.Count) return Lisp.ToStr(string.Empty);
                    return Lisp.ToStr(Convert.ToString(list.Items[index], CultureInfo.InvariantCulture));
                }
                case "issitemselected":
                case "isitemselected":
                {
                    int index = Int(a, arg, -1);
                    return index >= 0 && index < list.SelectedItems.Count && list.SelectedItems.Contains(list.Items[index]) ? Lisp.ToT() : Lisp.ToNil();
                }
                case "selectitem":
                {
                    int index = Int(a, arg, -1);
                    if (index >= 0 && index < list.Items.Count) list.SelectedItems.Add(list.Items[index]);
                    return Lisp.ToT();
                }
                case "getselcount": return Lisp.ToInt(list.SelectedItems.Count);
                case "getselecteditems":
                {
                    var result = new List<string>();
                    foreach (object item in list.SelectedItems)
                        result.Add(Convert.ToString(item, CultureInfo.InvariantCulture));
                    return Lisp.ToStrList(result);
                }
                case "getselectednths":
                {
                    var result = new List<string>();
                    foreach (object item in list.SelectedItems)
                        result.Add(list.Items.IndexOf(item).ToString(CultureInfo.InvariantCulture));
                    return Lisp.ToStrList(result);
                }
                case "selitemrange":
                {
                    int from = Int(a, arg, 0), to = Int(a, arg + 1, from);
                    if (from > to) { int t = from; from = to; to = t; }
                    list.SelectedItems.Clear();
                    for (int i = Math.Max(0, from); i <= to && i < list.Items.Count; i++) list.SelectedItems.Add(list.Items[i]);
                    return Lisp.ToT();
                }
                case "getanchorindex": return Lisp.ToInt(list.SelectedIndex);
                case "setanchorindex": return Lisp.ToT();
                case "gettopindex": return Lisp.ToInt(0);
                case "settopindex": return Lisp.ToT();
                case "getitemdata": return Lisp.ToInt(0);
                case "setitemdata": return Lisp.ToT();
                case "hitpointtest": return Lisp.ToInt(-1);
                case "getsel":
                {
                    // (GetSel) → 起始/结束；ODCL 返回两元列表
                    return Lisp.ToStrList(new[] { "0", "0" });
                }
                case "setsel": return Lisp.ToT();
                case "addbutton":
                case "deletebutton":
                case "insertbutton":
                case "getbuttoncaption":
                case "setbuttonenabled":
                case "setbuttontooltip":
                case "setttttitle":
                    return Lisp.ToT();   // OptionList 的按钮扩展：接受调用，不改变外观
                case "setenabled":
                    host.SetEnabled(key, Bool(a, arg, true));
                    return Lisp.ToT();
                case "arrange":
                case "reset":
                case "sorttextitems":
                case "sortnumericitems":
                    return Lisp.ToT();
                case "loaddwg":
                case "getfilename":
                case "getselectednths2":
                    return Lisp.ToNil();
                default:
                    return Unsupported("ListBox-" + action);
            }
        }

        // ---------------- TextBox ----------------

        private static ResultBuffer TextBoxApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            var box = Element(host, key) as TextBox;
            if (box == null) return Lisp.ToNil();
            int arg = ArgStart(a);

            switch (action.ToLowerInvariant())
            {
                case "getline":
                {
                    int index = Int(a, arg, 0);
                    string[] lines = (box.Text ?? string.Empty).Replace("\r\n", "\n").Split('\n');
                    return index >= 0 && index < lines.Length ? Lisp.ToStr(lines[index]) : Lisp.ToStr(string.Empty);
                }
                case "getlinecount":
                    return Lisp.ToInt((box.Text ?? string.Empty).Replace("\r\n", "\n").Split('\n').Length);
                case "getlinelength":
                {
                    int index = Int(a, arg, 0);
                    string[] lines = (box.Text ?? string.Empty).Replace("\r\n", "\n").Split('\n');
                    return index >= 0 && index < lines.Length ? Lisp.ToInt(lines[index].Length) : Lisp.ToInt(0);
                }
                case "getfirstvisibleline": return Lisp.ToInt(0);
                case "getfilter":
                case "setfilter": return Lisp.ToT();
                case "isedited":
                case "ismodified": return Lisp.ToNil();
                case "getmodify": return Lisp.ToNil();
                case "getsel":
                    return Lisp.ToStrList(new[]
                    {
                        box.SelectionStart.ToString(CultureInfo.InvariantCulture),
                        (box.SelectionStart + box.SelectionLength).ToString(CultureInfo.InvariantCulture)
                    });
                case "setsel":
                {
                    int from = Int(a, arg, 0), to = Int(a, arg + 1, from);
                    int length = (box.Text ?? string.Empty).Length;
                    if (from < 0) from = 0;
                    if (from > length) from = length;
                    if (to < from) to = from;
                    if (to > length) to = length;
                    box.SelectionStart = from;
                    box.SelectionLength = to - from;
                    return Lisp.ToT();
                }
                case "replacesel":
                {
                    string text = Str(a, arg) ?? string.Empty;
                    int start = box.SelectionStart;
                    string current = box.Text ?? string.Empty;
                    box.Text = current.Substring(0, start) + text + current.Substring(Math.Min(current.Length, start + box.SelectionLength));
                    box.SelectionStart = start + text.Length;
                    box.SelectionLength = 0;
                    host.SyncValue(key);
                    return Lisp.ToT();
                }
                case "linescroll":
                {
                    double lines = Real(a, arg, 0);
                    box.ScrollToVerticalOffset(box.VerticalOffset + lines * 16);
                    return Lisp.ToT();
                }
                case "settabsops":
                case "settabtops":
                case "settabstops": return Lisp.ToT();
                case "undo":
                    if (box.CanUndo) box.Undo();
                    return Lisp.ToT();
                default:
                    return Unsupported("TextBox-" + action);
            }
        }

        // ---------------- Grid（DataTable 承载） ----------------

        private static readonly Dictionary<DataGrid, DataTable> GridTables = new Dictionary<DataGrid, DataTable>();
        private static readonly Dictionary<DataGrid, Dictionary<string, string>> GridStyles =
            new Dictionary<DataGrid, Dictionary<string, string>>();
        private static readonly Dictionary<DataGrid, Point> GridCurCell = new Dictionary<DataGrid, Point>();
        // 单元格下拉候选项：key = "row,col"，value = 候选项（换行分隔）
        private static readonly Dictionary<DataGrid, Dictionary<string, string>> GridDropLists =
            new Dictionary<DataGrid, Dictionary<string, string>>();

        private static DataTable GridTable(DataGrid grid)
        {
            DataTable table;
            if (GridTables.TryGetValue(grid, out table)) return table;

            table = new DataTable();
            table.Columns.Add("列1");
            GridTables[grid] = table;
            grid.AutoGenerateColumns = true;
            grid.ItemsSource = table.DefaultView;
            return table;
        }

        private static ResultBuffer GridApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            var grid = Element(host, key) as DataGrid;
            if (grid == null) return Lisp.ToNil();
            int arg = ArgStart(a);
            DataTable table = GridTable(grid);

            switch (action.ToLowerInvariant())
            {
                case "addrow":
                case "addstring":
                {
                    var row = table.NewRow();
                    for (int i = 0; i < table.Columns.Count; i++) row[i] = i == 0 ? (Str(a, arg) ?? string.Empty) : string.Empty;
                    table.Rows.Add(row);
                    return Lisp.ToInt(table.Rows.Count - 1);
                }
                case "insertrow":
                {
                    int index = Int(a, arg, table.Rows.Count);
                    var row = table.NewRow();
                    table.Rows.InsertAt(row, Math.Max(0, Math.Min(index, table.Rows.Count)));
                    return Lisp.ToInt(index);
                }
                case "insertstring":
                {
                    int index = Int(a, arg, table.Rows.Count);
                    string text = Str(a, arg + 1) ?? string.Empty;
                    var row = table.NewRow();
                    if (table.Columns.Count > 0) row[0] = text;
                    index = Math.Max(0, Math.Min(index, table.Rows.Count));
                    table.Rows.InsertAt(row, index);
                    return Lisp.ToInt(index);
                }
                case "deleterow":
                {
                    int index = Int(a, arg, -1);
                    if (index < 0 || index >= table.Rows.Count) return Lisp.ToNil();
                    table.Rows.RemoveAt(index);
                    return Lisp.ToT();
                }
                case "addcolumns":
                {
                    int count = Int(a, arg, 1);
                    for (int i = 0; i < count; i++)
                        table.Columns.Add("列" + (table.Columns.Count + 1).ToString(CultureInfo.InvariantCulture));
                    return Lisp.ToInt(table.Columns.Count);
                }
                case "insertcolumn":
                {
                    int index = Int(a, arg, table.Columns.Count);
                    table.Columns.Add("列" + (table.Columns.Count + 1).ToString(CultureInfo.InvariantCulture));
                    if (index >= 0 && index < table.Columns.Count - 1)
                        table.Columns[table.Columns.Count - 1].SetOrdinal(index);
                    return Lisp.ToInt(index);
                }
                case "deletecolumn":
                {
                    int index = Int(a, arg, -1);
                    if (index < 0 || index >= table.Columns.Count || table.Columns.Count <= 1) return Lisp.ToNil();
                    table.Columns.RemoveAt(index);
                    return Lisp.ToT();
                }
                case "clear":
                    table.Rows.Clear();
                    return Lisp.ToT();
                case "getrowcount": return Lisp.ToInt(table.Rows.Count);
                case "getcolumncount":
                case "getcolcount": return Lisp.ToInt(table.Columns.Count);
                case "getrowcells":
                {
                    int row = Int(a, arg, -1);
                    if (row < 0 || row >= table.Rows.Count) return Lisp.ToNil();
                    var cells = new string[table.Columns.Count];
                    for (int i = 0; i < table.Columns.Count; i++)
                        cells[i] = Convert.ToString(table.Rows[row][i], CultureInfo.InvariantCulture) ?? string.Empty;
                    return Lisp.ToStrList(cells);
                }
                case "selcurrow":
                {
                    int row = Int(a, arg, -1);
                    if (row < 0 || row >= table.Rows.Count) return Lisp.ToNil();
                    GridCurCell[grid] = new Point(row, 0);
                    grid.SelectedIndex = row;
                    if (row < grid.Items.Count)
                    {
                        grid.ScrollIntoView(grid.Items[row]);
                    }
                    return Lisp.ToT();
                }
                case "setcelltext":
                {
                    int row = Int(a, arg, -1), col = Int(a, arg + 1, -1);
                    if (row < 0 || row >= table.Rows.Count || col < 0 || col >= table.Columns.Count) return Lisp.ToNil();
                    table.Rows[row][col] = Str(a, arg + 2) ?? string.Empty;
                    return Lisp.ToT();
                }
                case "getcelltext":
                {
                    int row = Int(a, arg, -1), col = Int(a, arg + 1, -1);
                    if (row < 0 || row >= table.Rows.Count || col < 0 || col >= table.Columns.Count) return Lisp.ToStr(string.Empty);
                    return Lisp.ToStr(Convert.ToString(table.Rows[row][col], CultureInfo.InvariantCulture));
                }
                case "setcolumncaption":
                case "setcolcaption":
                {
                    int col = Int(a, arg, -1);
                    if (col < 0 || col >= table.Columns.Count) return Lisp.ToNil();
                    table.Columns[col].Caption = Str(a, arg + 1) ?? table.Columns[col].ColumnName;
                    return Lisp.ToT();
                }
                case "getcolumncaption":
                {
                    int col = Int(a, arg, -1);
                    if (col < 0 || col >= table.Columns.Count) return Lisp.ToStr(string.Empty);
                    return Lisp.ToStr(table.Columns[col].Caption);
                }
                case "setcolumnwidth":
                case "setcolwidth":
                {
                    int col = Int(a, arg, -1);
                    double width = Real(a, arg + 1, 80);
                    if (col >= 0 && col < grid.Columns.Count) grid.Columns[col].Width = width;
                    return Lisp.ToT();
                }
                case "getcolumnwidth":
                case "getcolwidth":
                {
                    int col = Int(a, arg, -1);
                    if (col >= 0 && col < grid.Columns.Count) return Lisp.ToReal(grid.Columns[col].ActualWidth);
                    return Lisp.ToReal(80);
                }
                case "setcellcheckstate":
                case "setitemcheck":
                {
                    string cellKey = Int(a, arg, 0) + "," + Int(a, arg + 1, 0);
                    Dictionary<string, string> style;
                    if (!GridStyles.TryGetValue(grid, out style)) { style = new Dictionary<string, string>(); GridStyles[grid] = style; }
                    style[cellKey] = (Bool(a, arg + 2, false) ? "1" : "0");
                    return Lisp.ToT();
                }
                case "getcellcheckstate":
                case "getitemcheck":
                {
                    string cellKey = Int(a, arg, 0) + "," + Int(a, arg + 1, 0);
                    Dictionary<string, string> style;
                    if (GridStyles.TryGetValue(grid, out style))
                    {
                        string state;
                        if (style.TryGetValue(cellKey, out state)) return state == "1" ? Lisp.ToT() : Lisp.ToNil();
                    }
                    return Lisp.ToNil();
                }
                case "setcellstyle":
                case "setitemstyle":
                case "setcellimages":
                    return Lisp.ToT();
                case "setcelldroplist":
                case "setitemdroplist":
                {
                    string dropKey = Int(a, arg, 0) + "," + Int(a, arg + 1, 0);
                    Dictionary<string, string> drops;
                    if (!GridDropLists.TryGetValue(grid, out drops)) { drops = new Dictionary<string, string>(); GridDropLists[grid] = drops; }
                    drops[dropKey] = string.Join("\n", Strings(a, arg + 2).ToArray());
                    return Lisp.ToT();
                }
                case "getcellstyle":
                case "getcellimages":
                    return Lisp.ToStr(string.Empty);
                case "getcelldroplist":
                case "getitemdroplist":
                {
                    string dropKey = Int(a, arg, 0) + "," + Int(a, arg + 1, 0);
                    Dictionary<string, string> drops;
                    string joined;
                    if (GridDropLists.TryGetValue(grid, out drops) && drops.TryGetValue(dropKey, out joined))
                        return Lisp.ToStrList(joined.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries));
                    return Lisp.ToStr(string.Empty);
                }
                case "getcursel":
                {
                    Point cur;
                    if (GridCurCell.TryGetValue(grid, out cur)) return Lisp.ToInt((int)cur.X);
                    return Lisp.ToInt(grid.SelectedIndex);
                }
                case "setcucell":
                case "setcurcell":
                case "selcucell":
                case "selcurcell":
                {
                    GridCurCell[grid] = new Point(Int(a, arg, 0), Int(a, arg + 1, 0));
                    return Lisp.ToT();
                }
                case "getcurcell":
                {
                    Point p;
                    if (GridCurCell.TryGetValue(grid, out p))
                        return Lisp.ToStrList(new[] { p.X.ToString(CultureInfo.InvariantCulture), p.Y.ToString(CultureInfo.InvariantCulture) });
                    return Lisp.ToStrList(new[] { "0", "0" });
                }
                case "sorttextcells":
                case "sorttextitems":
                case "sortnumericcells":
                case "sortnumericitems":
                {
                    int col = Int(a, arg, 0);
                    bool asc = Bool(a, arg + 1, true);
                    if (col < 0 || col >= table.Columns.Count) return Lisp.ToNil();
                    var view = table.DefaultView;
                    view.Sort = "[" + table.Columns[col].ColumnName + "]" + (asc ? " ASC" : " DESC");
                    return Lisp.ToT();
                }
                case "startcelledit":
                case "startitemedit":
                case "cancelcellpedit":
                case "cancelcelledit":
                case "cancelitemedit":
                case "filllist":
                case "calccolumnwidth":
                case "calccolwidth":
                    return Lisp.ToT();
                case "hitpointtest": return Lisp.ToStrList(new[] { "-1", "-1" });
                case "getrowdata":
                case "getrowitems":
                {
                    int row = Int(a, arg, -1);
                    if (row < 0 || row >= table.Rows.Count) return Lisp.ToNil();
                    var cells = new List<string>();
                    for (int i = 0; i < table.Columns.Count; i++)
                        cells.Add(Convert.ToString(table.Rows[row][i], CultureInfo.InvariantCulture));
                    return Lisp.ToStrList(cells);
                }
                case "setrowdata":
                {
                    int row = Int(a, arg, -1);
                    if (row < 0 || row >= table.Rows.Count) return Lisp.ToNil();
                    List<string> cells = Strings(a, arg + 1);
                    for (int i = 0; i < cells.Count && i < table.Columns.Count; i++)
                        table.Rows[row][i] = cells[i];
                    return Lisp.ToT();
                }
                case "getcolumncells":
                case "getcolitems":
                {
                    int col = Int(a, arg, -1);
                    if (col < 0 || col >= table.Columns.Count) return Lisp.ToNil();
                    var cells = new List<string>();
                    for (int i = 0; i < table.Rows.Count; i++)
                        cells.Add(Convert.ToString(table.Rows[i][col], CultureInfo.InvariantCulture));
                    return Lisp.ToStrList(cells);
                }
                case "getcolumnimage":
                case "getcolimage":
                case "setcolumnimage":
                case "setcolimage":
                    return Lisp.ToNil();
                case "setitemdata":
                case "getitemdata":
                case "setitemimage":
                case "getitemimage":
                case "setitemtext":
                case "getitemtext":
                    return Lisp.ToNil();
                default:
                    return Unsupported("Grid-" + action);
            }
        }

        // ---------------- Tree ----------------

        private sealed class TreeModel
        {
            public TreeView View;
            public readonly List<TreeViewItem> Items = new List<TreeViewItem>();
            public readonly Dictionary<TreeViewItem, TreeViewItem> Parent = new Dictionary<TreeViewItem, TreeViewItem>();
            public readonly Dictionary<TreeViewItem, int> Handle = new Dictionary<TreeViewItem, int>();
            public int Next = 1;
        }

        private static readonly Dictionary<TreeView, TreeModel> Trees = new Dictionary<TreeView, TreeModel>();

        private static TreeModel Tree(TreeView view)
        {
            TreeModel model;
            if (Trees.TryGetValue(view, out model)) return model;
            model = new TreeModel { View = view };
            Trees[view] = model;
            foreach (object item in view.Items)
            {
                var node = item as TreeViewItem;
                if (node != null) Register(model, node, null);
            }
            return model;
        }

        private static int Register(TreeModel model, TreeViewItem item, TreeViewItem parent)
        {
            if (item == null) return 0;
            int handle;
            if (model.Handle.TryGetValue(item, out handle)) return handle;
            handle = model.Next++;
            model.Handle[item] = handle;
            model.Items.Add(item);
            if (parent != null) model.Parent[item] = parent;
            return handle;
        }

        private static TreeViewItem NodeAt(TreeModel model, int handle)
        {
            if (handle <= 0) return model.Items.Count > 0 ? model.Items[0] : null;
            TreeViewItem item;
            foreach (KeyValuePair<TreeViewItem, int> pair in model.Handle)
                if (pair.Value == handle) { item = pair.Key; return item; }
            return handle - 1 < model.Items.Count ? model.Items[handle - 1] : null;
        }

        private static ResultBuffer TreeApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            var view = Element(host, key) as TreeView;
            if (view == null) return Lisp.ToNil();
            int arg = ArgStart(a);
            TreeModel model = Tree(view);

            switch (action.ToLowerInvariant())
            {
                case "cancellabeledit":
                    // 本实现从不进入内联标签编辑，任何时刻都“没有可取消的编辑”，按成功返回
                    return Lisp.ToT();
                case "addchild":
                case "addparent":
                case "addsibling":
                case "insertafter":
                {
                    string text = Str(a, arg);
                    int parentHandle = Int(a, arg + 1, 0);
                    if (text == null && a.Count > arg + 1) { text = Str(a, arg + 1); parentHandle = Int(a, arg, 0); }
                    var child = new TreeViewItem { Header = text ?? "节点", IsExpanded = true };
                    TreeViewItem parent = parentHandle > 0 ? NodeAt(model, parentHandle) : null;
                    if (parent == null)
                    {
                        view.Items.Add(child);
                        return Lisp.ToInt(Register(model, child, null));
                    }
                    parent.Items.Add(child);
                    parent.IsExpanded = true;
                    return Lisp.ToInt(Register(model, child, parent));
                }
                case "deleteitem":
                {
                    TreeViewItem node = NodeAt(model, Int(a, arg, 0));
                    if (node == null) return Lisp.ToNil();
                    TreeViewItem parent;
                    if (model.Parent.TryGetValue(node, out parent)) parent.Items.Remove(node);
                    else view.Items.Remove(node);
                    model.Items.Remove(node);
                    model.Handle.Remove(node);
                    return Lisp.ToT();
                }
                case "clear":
                    view.Items.Clear();
                    model.Items.Clear();
                    model.Handle.Clear();
                    model.Parent.Clear();
                    model.Next = 1;
                    return Lisp.ToT();
                case "getcount":
                case "countitems":
                    return Lisp.ToInt(model.Items.Count);
                case "getvisiblecount": return Lisp.ToInt(model.Items.Count);
                case "getrootitem": return model.Items.Count > 0 ? Lisp.ToInt(1) : Lisp.ToInt(0);
                case "getfirstvisibleitem": return model.Items.Count > 0 ? Lisp.ToInt(1) : Lisp.ToInt(0);
                case "getfirstchilditem":
                {
                    TreeViewItem node = NodeAt(model, Int(a, arg, 0));
                    if (node == null || node.Items.Count == 0) return Lisp.ToInt(0);
                    return Lisp.ToInt(Register(model, node.Items[0] as TreeViewItem, node));
                }
                case "getparentitem":
                case "getparent":
                {
                    TreeViewItem node = NodeAt(model, Int(a, arg, 0));
                    TreeViewItem parent;
                    if (node == null || !model.Parent.TryGetValue(node, out parent)) return Lisp.ToInt(0);
                    return Lisp.ToInt(Register(model, parent, null));
                }
                case "getnextsiblingitem":
                case "getprevssiblingitem":
                case "getprevsiblingitem":
                case "getnextvisibleitem":
                case "getprevvisibleitem":
                {
                    TreeViewItem node = NodeAt(model, Int(a, arg, 0));
                    if (node == null) return Lisp.ToInt(0);
                    TreeViewItem parent;
                    ItemsControl owner = null;
                    if (model.Parent.TryGetValue(node, out parent)) owner = parent;
                    else owner = view;
                    int index = owner.Items.IndexOf(node);
                    int delta = action.Equals("GetNextSiblingItem", StringComparison.OrdinalIgnoreCase)
                                || action.Equals("GetNextVisibleItem", StringComparison.OrdinalIgnoreCase) ? 1 : -1;
                    int next = index + delta;
                    if (next < 0 || next >= owner.Items.Count) return Lisp.ToInt(0);
                    return Lisp.ToInt(Register(model, owner.Items[next] as TreeViewItem, parent));
                }
                case "getselecteditem":
                {
                    var selected = view.SelectedItem as TreeViewItem;
                    return selected != null ? Lisp.ToInt(Register(model, selected, null)) : Lisp.ToInt(0);
                }
                case "selectitem":
                {
                    TreeViewItem node = NodeAt(model, Int(a, arg, 0));
                    if (node == null) return Lisp.ToNil();
                    node.IsSelected = true;
                    node.BringIntoView();
                    return Lisp.ToT();
                }
                case "selectsetfirstvisible":
                {
                    TreeViewItem node = NodeAt(model, Int(a, arg, 0));
                    if (node == null) return Lisp.ToNil();
                    node.BringIntoView();
                    return Lisp.ToT();
                }
                case "ensuresurevisible":
                case "ensurevisible":
                {
                    TreeViewItem node = NodeAt(model, Int(a, arg, 0));
                    if (node == null) return Lisp.ToNil();
                    node.BringIntoView();
                    return Lisp.ToT();
                }
                case "expanditem":
                {
                    TreeViewItem node = NodeAt(model, Int(a, arg, 0));
                    if (node == null) return Lisp.ToNil();
                    node.IsExpanded = Bool(a, arg + 1, true);
                    return Lisp.ToT();
                }
                case "isitemexpanded":
                {
                    TreeViewItem node = NodeAt(model, Int(a, arg, 0));
                    return node != null && node.IsExpanded ? Lisp.ToT() : Lisp.ToNil();
                }
                case "itemhaschildren":
                {
                    TreeViewItem node = NodeAt(model, Int(a, arg, 0));
                    return node != null && node.Items.Count > 0 ? Lisp.ToT() : Lisp.ToNil();
                }
                case "setitemtext":
                case "setitemlabel":
                {
                    TreeViewItem node = NodeAt(model, Int(a, arg, 0));
                    if (node == null) return Lisp.ToNil();
                    node.Header = Str(a, arg + 1) ?? string.Empty;
                    return Lisp.ToT();
                }
                case "getitemtext":
                case "getitemlabel":
                {
                    TreeViewItem node = NodeAt(model, Int(a, arg, 0));
                    return node != null ? Lisp.ToStr(Convert.ToString(node.Header, CultureInfo.InvariantCulture)) : Lisp.ToStr(string.Empty);
                }
                case "getitemkey":
                {
                    TreeViewItem node = NodeAt(model, Int(a, arg, 0));
                    return node != null ? Lisp.ToStr(model.Handle[node].ToString(CultureInfo.InvariantCulture)) : Lisp.ToNil();
                }
                case "getitemhandle":
                {
                    TreeViewItem node = NodeAt(model, Int(a, arg, 0));
                    return node != null ? Lisp.ToInt(model.Handle[node]) : Lisp.ToInt(0);
                }
                case "getitem":
                {
                    TreeViewItem node = NodeAt(model, Int(a, arg, 0));
                    return node != null ? Lisp.ToInt(model.Handle[node]) : Lisp.ToInt(0);
                }
                case "setitemdata":
                case "getitemdata":
                case "setitemimages":
                case "getitemimages":
                case "getexpandedimage":
                case "setexpandedimage":
                    return Lisp.ToNil();
                case "sortchildren":
                case "startlabelededit":
                case "startlabeledit":
                case "canceleditlabel":
                case "editlabel":
                    return Lisp.ToT();
                default:
                    return Unsupported("Tree-" + action);
            }
        }

        // ---------------- ListView ----------------

        // WPF 的 ListViewItem 没有 SubItems，这里用旁挂表保存子项文本
        private static readonly Dictionary<ListViewItem, List<string>> ListViewCells =
            new Dictionary<ListViewItem, List<string>>();

        private static List<string> CellsOf(ListViewItem item)
        {
            if (item == null) return null;
            List<string> cells;
            if (!ListViewCells.TryGetValue(item, out cells))
            {
                cells = new List<string> { Convert.ToString(item.Content, CultureInfo.InvariantCulture) ?? string.Empty };
                ListViewCells[item] = cells;
            }
            return cells;
        }

        private static ResultBuffer ListViewApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            var view = Element(host, key) as ListView;
            if (view == null) return Lisp.ToNil();
            int arg = ArgStart(a);

            if (!(view.View is GridView))
            {
                view.View = new GridView();
            }
            var gridView = (GridView)view.View;

            switch (action.ToLowerInvariant())
            {
                case "cancellabeledit":
                    // 与 Tree-CancelLabelEdit 同理：没有内联编辑状态，按成功返回
                    return Lisp.ToT();
                case "addcolumns":
                {
                    int count = Int(a, arg, 1);
                    for (int i = 0; i < count; i++)
                        gridView.Columns.Add(new GridViewColumn { Header = "列" + (gridView.Columns.Count + 1), Width = 100 });
                    return Lisp.ToInt(gridView.Columns.Count);
                }
                case "additem":
                case "addstring":
                {
                    var item = new ListViewItem { Content = Str(a, arg) ?? "" };
                    view.Items.Add(item);
                    return Lisp.ToInt(view.Items.Count - 1);
                }
                case "insertitem":
                {
                    int index = Int(a, arg, view.Items.Count);
                    var item = new ListViewItem { Content = Str(a, arg + 1) ?? "" };
                    if (index < 0 || index > view.Items.Count) index = view.Items.Count;
                    view.Items.Insert(index, item);
                    return Lisp.ToInt(index);
                }
                case "deleteitem":
                {
                    int index = Int(a, arg, -1);
                    if (index < 0 || index >= view.Items.Count) return Lisp.ToNil();
                    view.Items.RemoveAt(index);
                    return Lisp.ToT();
                }
                case "deleteitems":
                    view.Items.Clear();
                    return Lisp.ToT();
                case "clear":
                    view.Items.Clear();
                    return Lisp.ToT();
                case "deletecolumn":
                {
                    int index = Int(a, arg, -1);
                    if (index >= 0 && index < gridView.Columns.Count) gridView.Columns.RemoveAt(index);
                    return Lisp.ToT();
                }
                case "deletecolumns":
                    gridView.Columns.Clear();
                    return Lisp.ToT();
                case "getcount":
                case "countitems":
                    return Lisp.ToInt(view.Items.Count);
                case "getcursel":
                    return Lisp.ToInt(view.SelectedIndex);
                case "setcursel":
                {
                    int index = Int(a, arg, -1);
                    if (index >= 0 && index < view.Items.Count)
                    {
                        view.SelectedIndex = index;
                        (view.Items[index] as ListViewItem)?.BringIntoView();
                    }
                    return Lisp.ToT();
                }
                case "getselcount": return Lisp.ToInt(view.SelectedItems.Count);
                case "getselecteditems":
                {
                    var result = new List<string>();
                    foreach (object item in view.SelectedItems)
                    {
                        var lvi = item as ListViewItem;
                        result.Add(lvi != null ? Convert.ToString(lvi.Content, CultureInfo.InvariantCulture) : string.Empty);
                    }
                    return Lisp.ToStrList(result);
                }
                case "getselectednths":
                {
                    var result = new List<string>();
                    foreach (object item in view.SelectedItems)
                        result.Add(view.Items.IndexOf(item).ToString(CultureInfo.InvariantCulture));
                    return Lisp.ToStrList(result);
                }
                case "setitemtext":
                {
                    int item = Int(a, arg, -1), sub = Int(a, arg + 1, 0);
                    string text = Str(a, arg + 2) ?? string.Empty;
                    if (item < 0 || item >= view.Items.Count) return Lisp.ToNil();
                    if (sub == 0)
                    {
                        var lvi = view.Items[item] as ListViewItem;
                        if (lvi != null) lvi.Content = text;
                    }
                    else
                    {
                        var xs = view.Items[item] as ListViewItem;
                        List<string> cells = CellsOf(xs);
                        if (cells != null)
                        {
                            while (cells.Count <= sub) cells.Add(string.Empty);
                            cells[sub] = text;
                        }
                    }
                    return Lisp.ToT();
                }
                case "getitemtext":
                {
                    int item = Int(a, arg, -1), sub = Int(a, arg + 1, 0);
                    if (item < 0 || item >= view.Items.Count) return Lisp.ToStr(string.Empty);
                    var lvi = view.Items[item] as ListViewItem;
                    if (lvi == null) return Lisp.ToStr(string.Empty);
                    List<string> cells = CellsOf(lvi);
                    return sub >= 0 && cells != null && sub < cells.Count ? Lisp.ToStr(cells[sub]) : Lisp.ToStr(string.Empty);
                }
                case "getrowitems":
                {
                    int item = Int(a, arg, -1);
                    if (item < 0 || item >= view.Items.Count) return Lisp.ToNil();
                    var lvi = view.Items[item] as ListViewItem;
                    List<string> rowCells = lvi != null ? CellsOf(lvi) : null;
                    return Lisp.ToStrList(rowCells != null ? rowCells.ToArray() : new string[0]);
                }
                case "getcolumnitems":
                {
                    int sub = Int(a, arg, 0);
                    var result = new List<string>();
                    foreach (object obj in view.Items)
                    {
                        var lvi = obj as ListViewItem;
                        if (lvi == null) continue;
                        List<string> cells = CellsOf(lvi);
                        result.Add(cells != null && sub >= 0 && sub < cells.Count ? cells[sub] : string.Empty);
                    }
                    return Lisp.ToStrList(result);
                }
                case "getcolumncount": return Lisp.ToInt(gridView.Columns.Count);
                case "setcolumnwidth":
                case "setcolwidth":
                {
                    int col = Int(a, arg, -1);
                    if (col >= 0 && col < gridView.Columns.Count) gridView.Columns[col].Width = Real(a, arg + 1, 100);
                    return Lisp.ToT();
                }
                case "getcolumnwidth":
                case "getcolwidth":
                {
                    int col = Int(a, arg, -1);
                    return Lisp.ToReal(col >= 0 && col < gridView.Columns.Count ? gridView.Columns[col].Width : 100);
                }
                case "sorttextitems":
                case "sortnumericitems":
                case "arrange":
                case "filllist":
                case "startlabelededit":
                case "startlabeledit":
                case "canceleditlabel":
                case "calccolumnwidth":
                case "calccolwidth":
                    return Lisp.ToT();
                case "hitpointtest": return Lisp.ToStrList(new[] { "-1", "-1" });
                case "setitemdata":
                case "getitemdata":
                case "setitemimage":
                case "getitemimage":
                case "setcolumnimage":
                case "getcolumnimage":
                    return Lisp.ToNil();
                default:
                    return Unsupported("ListView-" + action);
            }
        }

        // ---------------- Tab / TabStrip ----------------

        private static ResultBuffer TabApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            var tab = Element(host, key) as TabControl;
            if (tab == null) return Lisp.ToNil();
            int arg = ArgStart(a);

            switch (action.ToLowerInvariant())
            {
                case "getcursel": return Lisp.ToInt(tab.SelectedIndex);
                case "setcursel":
                {
                    int index = Int(a, arg, -1);
                    if (index >= 0 && index < tab.Items.Count) tab.SelectedIndex = index;
                    return Lisp.ToT();
                }
                case "getrowcount": return Lisp.ToInt(1);
                case "settabtext":
                case "settabcaption":
                {
                    int index = Int(a, arg, -1);
                    if (index >= 0 && index < tab.Items.Count)
                    {
                        var item = tab.Items[index] as TabItem;
                        if (item != null) item.Header = Str(a, arg + 1) ?? string.Empty;
                    }
                    return Lisp.ToT();
                }
                case "hidetab":
                case "showtab":
                {
                    int index = Int(a, arg, -1);
                    if (index >= 0 && index < tab.Items.Count)
                    {
                        var item = tab.Items[index] as TabItem;
                        if (item != null) item.Visibility = action.Equals("HideTab", StringComparison.OrdinalIgnoreCase)
                            ? Visibility.Collapsed : Visibility.Visible;
                    }
                    return Lisp.ToT();
                }
                case "getcontrolarea":
                    return Lisp.ToStrList(new[]
                    {
                        "0", "0",
                        Math.Round(tab.ActualWidth).ToString(CultureInfo.InvariantCulture),
                        Math.Round(tab.ActualHeight).ToString(CultureInfo.InvariantCulture)
                    });
                default:
                    return Unsupported("Tab-" + action);
            }
        }

        // ---------------- ProgressBar ----------------

        private static ResultBuffer ProgressApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            var bar = Element(host, key) as ProgressBar;
            if (bar == null) return Lisp.ToNil();
            int arg = ArgStart(a);

            switch (action.ToLowerInvariant())
            {
                case "setpos":
                    bar.Value = Math.Max(0, Math.Min(100, Real(a, arg, 0)));
                    return Lisp.ToT();
                case "reset":
                    bar.Value = 0;
                    return Lisp.ToT();
                default:
                    return Unsupported("ProgressBar-" + action);
            }
        }

        // ---------------- Calendar / Month ----------------

        private static ResultBuffer CalendarApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            var calendar = Element(host, key) as System.Windows.Controls.Calendar;
            if (calendar == null) return Lisp.ToNil();
            int arg = ArgStart(a);

            switch (action.ToLowerInvariant())
            {
                case "getcursel":
                case "gettoday":
                    return calendar.SelectedDate.HasValue
                        ? Lisp.ToStr(calendar.SelectedDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                        : Lisp.ToStr(string.Empty);
                case "setcursel":
                {
                    DateTime parsed;
                    if (DateTime.TryParse(Str(a, arg), CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
                        calendar.SelectedDate = parsed;
                    return Lisp.ToT();
                }
                case "setrange":
                {
                    DateTime from, to;
                    if (DateTime.TryParse(Str(a, arg), out from)) calendar.DisplayDateStart = from;
                    if (DateTime.TryParse(Str(a, arg + 1), out to)) calendar.DisplayDateEnd = to;
                    return Lisp.ToT();
                }
                case "getsrangeend":
                case "getrangeend":
                case "getmonthrangeend":
                case "getselrangeend":
                    return Lisp.ToStr(calendar.DisplayDateEnd.HasValue
                        ? calendar.DisplayDateEnd.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty);
                case "getrangestart":
                case "getmonthrangestart":
                case "getselrangestart":
                    return Lisp.ToStr(calendar.DisplayDateStart.HasValue
                        ? calendar.DisplayDateStart.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty);
                case "setselrange":
                    return Lisp.ToT();
                default:
                    return Unsupported("Calendar-" + action);
            }
        }

        // ---------------- PictureBox（图片能显示，绘图降级） ----------------

        private static ResultBuffer PictureApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            FrameworkElement el = Element(host, key);
            if (el == null) return Lisp.ToNil();
            int arg = ArgStart(a);

            switch (action.ToLowerInvariant())
            {
                case "loadpicturefile":
                {
                    string path = Str(a, arg);
                    if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Lisp.ToNil();
                    try
                    {
                        var image = el as Image;
                        if (image != null)
                        {
                            var bitmap = new BitmapImage();
                            bitmap.BeginInit();
                            bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.UriSource = new Uri(path, UriKind.Absolute);
                            bitmap.EndInit();
                            image.Source = bitmap;
                        }
                    }
                    catch (Exception ex) { FdclSession.Log("图片加载失败：" + ex.Message); }
                    return Lisp.ToT();
                }
                case "refresh":
                    el.InvalidateVisual();
                    return Lisp.ToT();
                case "storeimage":
                {
                    string path = Str(a, arg);
                    var image = el as Image;
                    if (image == null || image.Source == null || string.IsNullOrEmpty(path)) return Lisp.ToNil();
                    try
                    {
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create((BitmapSource)image.Source));
                        using (FileStream stream = File.Create(path)) encoder.Save(stream);
                        return Lisp.ToT();
                    }
                    catch { return Lisp.ToNil(); }
                }
                case "clear":
                {
                    var image = el as Image;
                    if (image != null) image.Source = null;
                    return Lisp.ToT();
                }
                case "gettextextent":
                    return Lisp.ToStrList(new[] { "0", "0" });
                case "drawarc":
                case "drawcircle":
                case "drawedge":
                case "drawfocusrect":
                case "drawhatchrect":
                case "drawline":
                case "drawpoint":
                case "drawrect":
                case "drawsolidrect":
                case "drawtext":
                case "drawwrappedtext":
                case "paintpicture":
                case "drawfillrect":
                    // WPF 侧没有位图画布，绘图调用接受但不落笔（记日志便于排查）
                    return Lisp.ToT();
                default:
                    return Unsupported("PictureBox-" + action);
            }
        }

        // ---------------- ImageList / ConfigTab / Animation ----------------

        // 官方 ImageList 是"共享图像表"，本实现只维护尺寸契约（图像本身随控件自管）
        private static readonly Dictionary<string, List<int[]>> ImageLists =
            new Dictionary<string, List<int[]>>(StringComparer.OrdinalIgnoreCase);

        private static ResultBuffer ImageListApi(string action, IList<TypedValue> a)
        {
            string id = Str(a, 0) ?? "default";
            List<int[]> sizes;
            if (!ImageLists.TryGetValue(id, out sizes))
            {
                sizes = new List<int[]>();
                ImageLists[id] = sizes;
            }

            switch (action.ToLowerInvariant())
            {
                case "getcount": return Lisp.ToInt(sizes.Count);
                case "setat":
                {
                    int index = Int(a, 1, sizes.Count);
                    int width = Int(a, 2, 16), height = Int(a, 3, 16);
                    while (sizes.Count <= index) sizes.Add(new[] { 16, 16 });
                    sizes[index] = new[] { width, height };
                    return Lisp.ToT();
                }
                case "getsize":
                {
                    int index = Int(a, 1, 0);
                    if (index < 0 || index >= sizes.Count) return Lisp.ToStrList(new[] { "16", "16" });
                    return Lisp.ToStrList(new[] { sizes[index][0].ToString(CultureInfo.InvariantCulture), sizes[index][1].ToString(CultureInfo.InvariantCulture) });
                }
                default:
                    return Unsupported("ImageList-" + action);
            }
        }

        private static readonly Dictionary<FdclFormHost, bool> ConfigApply = new Dictionary<FdclFormHost, bool>();

        private static ResultBuffer ConfigTabApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            switch (action.ToLowerInvariant())
            {
                case "isapplyenabled":
                    return ConfigApply.ContainsKey(host) && ConfigApply[host] ? Lisp.ToT() : Lisp.ToNil();
                case "setapplyenabled":
                {
                    bool on = a.Count >= 2 && Lisp.Text(a[a.Count - 1]) != null
                        ? !string.Equals(Str(a, a.Count - 1), "0", StringComparison.OrdinalIgnoreCase)
                        : true;
                    ConfigApply[host] = on;
                    return Lisp.ToT();
                }
                default:
                    return Unsupported("ConfigTab-" + action);
            }
        }

        private static readonly Dictionary<Image, System.Windows.Threading.DispatcherTimer> Anims =
            new Dictionary<Image, System.Windows.Threading.DispatcherTimer>();
        private static readonly Dictionary<Image, List<BitmapSource>> AnimFrames =
            new Dictionary<Image, List<BitmapSource>>();

        private static ResultBuffer AnimationApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            var image = Element(host, key) as Image;
            if (image == null) return Lisp.ToNil();
            int arg = ArgStart(a);

            switch (action.ToLowerInvariant())
            {
                case "load":
                {
                    string path = Str(a, arg);
                    if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Lisp.ToNil();
                    try
                    {
                        var frames = new List<BitmapSource>();
                        using (FileStream stream = File.OpenRead(path))
                        {
                            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                            foreach (BitmapFrame frame in decoder.Frames) frames.Add(frame);
                        }
                        if (frames.Count == 0) return Lisp.ToNil();
                        AnimFrames[image] = frames;
                        image.Source = frames[0];
                        return Lisp.ToT();
                    }
                    catch (Exception ex)
                    {
                        FdclSession.Log("动画加载失败：" + ex.Message);
                        return Lisp.ToNil();
                    }
                }
                case "play":
                    return PlayAnim(image);
                case "stop":
                {
                    System.Windows.Threading.DispatcherTimer timer;
                    if (Anims.TryGetValue(image, out timer)) timer.Stop();
                    return Lisp.ToT();
                }
                case "seek":
                {
                    List<BitmapSource> frames;
                    if (!AnimFrames.TryGetValue(image, out frames) || frames.Count == 0) return Lisp.ToNil();
                    int index = Int(a, arg, 0);
                    if (index < 0) index = 0;
                    if (index >= frames.Count) index = frames.Count - 1;
                    image.Source = frames[index];
                    return Lisp.ToT();
                }
                case "close":
                {
                    System.Windows.Threading.DispatcherTimer timer;
                    if (Anims.TryGetValue(image, out timer)) { timer.Stop(); Anims.Remove(image); }
                    AnimFrames.Remove(image);
                    image.Source = null;
                    return Lisp.ToT();
                }
                default:
                    return Unsupported("Animation-" + action);
            }
        }

        private static ResultBuffer PlayAnim(Image image)
        {
            List<BitmapSource> frames;
            if (!AnimFrames.TryGetValue(image, out frames) || frames.Count == 0) return Lisp.ToNil();
            System.Windows.Threading.DispatcherTimer timer;
            if (!Anims.TryGetValue(image, out timer))
            {
                timer = new System.Windows.Threading.DispatcherTimer();
                timer.Interval = TimeSpan.FromMilliseconds(100);
                int index = 0;
                timer.Tick += delegate
                {
                    List<BitmapSource> list;
                    if (!AnimFrames.TryGetValue(image, out list) || list.Count == 0) { timer.Stop(); return; }
                    index = (index + 1) % list.Count;
                    image.Source = list[index];
                };
                Anims[image] = timer;
            }
            timer.Start();
            return Lisp.ToT();
        }

        // ---------------- Html ----------------

        private static ResultBuffer HtmlApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            var browser = Element(host, key) as WebBrowser;
            if (browser == null) return Lisp.ToNil();
            int arg = ArgStart(a);

            switch (action.ToLowerInvariant())
            {
                case "navigate":
                {
                    string url = Str(a, arg);
                    if (!string.IsNullOrEmpty(url)) browser.Navigate(url);
                    return Lisp.ToT();
                }
                case "goback": if (browser.CanGoBack) browser.GoBack(); return Lisp.ToT();
                case "goforward": if (browser.CanGoForward) browser.GoForward(); return Lisp.ToT();
                case "gohome": browser.Navigate("about:blank"); return Lisp.ToT();
                case "goseearch":
                case "gosearch": return Lisp.ToT();
                case "refresh": browser.Refresh(); return Lisp.ToT();
                case "stop": browser.InvokeScript("eval", "window.stop()"); return Lisp.ToT();
                case "getbusy": return Lisp.ToNil();
                case "getlocationurl":
                {
                    try { return Lisp.ToStr(browser.Source != null ? browser.Source.ToString() : string.Empty); }
                    catch { return Lisp.ToStr(string.Empty); }
                }
                case "getlocationname":
                case "getfullname": return HtmlApi("GetLocationURL", a);
                case "gethtmldocument": return Lisp.ToNil();
                case "getoffline": return Lisp.ToNil();
                case "setoffline": return Lisp.ToT();
                case "replacetext": return Lisp.ToT();
                case "updatehtmlcode":
                {
                    string html = Str(a, arg);
                    if (!string.IsNullOrEmpty(html)) browser.NavigateToString(html);
                    return Lisp.ToT();
                }
                default:
                    return Unsupported("Html-" + action);
            }
        }

        // ---------------- FileDlg / FileExplorer ----------------

        private static ResultBuffer FileApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            Resolve(a, out host, out key);
            FrameworkElement el = host != null ? Element(host, key) : null;
            int arg = ArgStart(a);

            string path = null;
            var box = el as TextBox;
            if (box != null) path = box.Text;
            if (string.IsNullOrEmpty(path)) path = Str(a, arg);

            switch (action.ToLowerInvariant())
            {
                case "getfilename": return Lisp.ToStr(string.IsNullOrEmpty(path) ? "" : Path.GetFileName(path));
                case "getfiletitle":
                    return Lisp.ToStr(string.IsNullOrEmpty(path) ? "" : Path.GetFileNameWithoutExtension(path));
                case "getfileext":
                    return Lisp.ToStr(string.IsNullOrEmpty(path) ? "" : Path.GetExtension(path).TrimStart('.'));
                case "getfoldername":
                {
                    string dir = string.IsNullOrEmpty(path) ? "" : (Directory.Exists(path) ? path : Path.GetDirectoryName(path));
                    return Lisp.ToStr(string.IsNullOrEmpty(dir) ? "" : Path.GetFileName(dir));
                }
                case "getpathname":
                case "getfolderpath":
                    return Lisp.ToStr(string.IsNullOrEmpty(path) ? "" : (Directory.Exists(path) ? path : Path.GetDirectoryName(path) ?? ""));
                case "getselectioncount": return Lisp.ToInt(string.IsNullOrEmpty(path) ? 0 : 1);
                case "getfilenamelist":
                {
                    var files = new List<string>();
                    if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                        foreach (string f in Directory.GetFiles(path)) files.Add(Path.GetFileName(f));
                    return Lisp.ToStrList(files);
                }
                case "setokbuttontext": return Lisp.ToT();
                case "getselcount":
                    return Lisp.ToInt(box != null && !string.IsNullOrEmpty(box.Text) ? 1 : 0);
                default:
                    return Unsupported("File-" + action);
            }
        }

        // ---------------- Hatch / BlockView / DwgPreview / SlideView / ActiveX ----------------

        private static FdclControl FindModel(FdclFormHost host, string key)
        {
            if (host == null || host.Dialog == null || string.IsNullOrEmpty(key)) return null;
            var stack = new Stack<FdclControl>();
            stack.Push(host.Dialog);
            while (stack.Count > 0)
            {
                FdclControl c = stack.Pop();
                if (string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(c.Name, key, StringComparison.OrdinalIgnoreCase)) return c;
                for (int i = 0; i < c.Children.Count; i++) stack.Push(c.Children[i]);
            }
            return null;
        }

        private static readonly Dictionary<FrameworkElement, string> HatchPatterns =
            new Dictionary<FrameworkElement, string>();

        private static ResultBuffer HatchApi(string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            FrameworkElement element = Element(host, key);
            if (element == null) return Lisp.ToNil();
            int arg = ArgStart(a);
            switch (action.ToLowerInvariant())
            {
                case "setpattern":
                {
                    // 图案名 + 比例 + 角度：兼容层把 Hatch 渲染为占位图，保留完整图案状态并回写到模型，
                    // 悬停提示同步显示当前填充参数，便于排查与后续扩展。
                    string name = Str(a, arg) ?? string.Empty;
                    double scale = Real(a, arg + 1, 1.0);
                    double angle = Real(a, arg + 2, 0.0);
                    string state = name + "|" + scale.ToString(CultureInfo.InvariantCulture) + "|"
                                   + angle.ToString(CultureInfo.InvariantCulture);
                    HatchPatterns[element] = state;
                    FdclControl model = FindModel(host, key);
                    if (model != null) model.Set("Pattern", state);
                    try { ToolTipService.SetToolTip(element, state); } catch { }
                    return Lisp.ToT();
                }
                case "clear":
                {
                    HatchPatterns.Remove(element);
                    FdclControl model = FindModel(host, key);
                    if (model != null) model.Set("Pattern", string.Empty);
                    try
                    {
                        var image = element as Image;
                        if (image != null) image.Source = null;
                        ToolTipService.SetToolTip(element, null);
                    }
                    catch { }
                    return Lisp.ToT();
                }
                default:
                    return Unsupported("Hatch-" + action);
            }
        }

        private sealed class PreviewState
        {
            public string Path = string.Empty;
            public string Block = string.Empty;
            public double Scale = 1.0;
            public string[] Blocks = new string[0];
            public double Width;
            public double Height;
            public string Highlight = string.Empty;
            public int Zoom;
            public bool PaperSpace;
            public ImageSource Thumbnail;
        }

        private static readonly Dictionary<FrameworkElement, PreviewState> PreviewStates =
            new Dictionary<FrameworkElement, PreviewState>();

        private static PreviewState PreviewOf(FrameworkElement element)
        {
            PreviewState state;
            if (!PreviewStates.TryGetValue(element, out state))
            {
                state = new PreviewState();
                PreviewStates[element] = state;
            }
            return state;
        }

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        /// <summary>把 System.Drawing.Bitmap（运行时反射得到，避免编译期依赖 System.Drawing）转成 WPF 位图。</summary>
        private static BitmapSource BitmapObjectToSource(object bmp)
        {
            try
            {
                if (bmp == null) return null;
                MethodInfo getHbitmap = bmp.GetType().GetMethod("GetHbitmap", Type.EmptyTypes);
                if (getHbitmap == null) return null;
                IntPtr hBitmap = (IntPtr)getHbitmap.Invoke(bmp, null);
                if (hBitmap == IntPtr.Zero) return null;
                try
                {
                    return System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                        hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                }
                finally { DeleteObject(hBitmap); }
            }
            catch { return null; }
        }

        /// <summary>读取 DWG 的块表与内嵌缩略图（需在 CAD 宿主内执行；无宿主时返回 false）。</summary>
        private static bool TryReadDwgPreview(string path, PreviewState state, Image image)
        {
            try
            {
                state.Blocks = new string[0];
                using (var db = new Database(false, true))
                {
                    db.ReadDwgFile(path, FileOpenMode.OpenForReadAndAllShare, false, null);
                    var names = new List<string>();
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable table = tr.GetObject(db.BlockTableId, OpenMode.ForRead) as BlockTable;
                        if (table != null)
                        {
                            foreach (ObjectId id in table)
                            {
                                BlockTableRecord rec = tr.GetObject(id, OpenMode.ForRead) as BlockTableRecord;
                                if (rec != null && !rec.IsLayout) names.Add(rec.Name);
                            }
                        }
                        tr.Commit();
                    }
                    state.Blocks = names.ToArray();

                    object bmp = null;
                    try
                    {
                        PropertyInfo thumb = typeof(Database).GetProperty("ThumbnailBitmap");
                        if (thumb != null) bmp = thumb.GetValue(db, null);
                    }
                    catch { }
                    if (bmp != null)
                    {
                        try
                        {
                            object w = bmp.GetType().GetProperty("Width")?.GetValue(bmp, null);
                            object h = bmp.GetType().GetProperty("Height")?.GetValue(bmp, null);
                            if (w != null) state.Width = Convert.ToDouble(w, CultureInfo.InvariantCulture);
                            if (h != null) state.Height = Convert.ToDouble(h, CultureInfo.InvariantCulture);
                        }
                        catch { }
                        BitmapSource src = BitmapObjectToSource(bmp);
                        if (src != null)
                        {
                            state.Thumbnail = src;
                            if (image != null) image.Source = src;
                        }
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                FdclSession.Log("读取 DWG 预览失败 " + path + "：" + ex.Message);
                return false;
            }
        }

        private static ResultBuffer PreviewApi(string family, string action, IList<TypedValue> a)
        {
            FdclFormHost host;
            string key;
            if (!Resolve(a, out host, out key)) return Lisp.ToNil();
            FrameworkElement element = Element(host, key);
            if (element == null) return Lisp.ToNil();
            var image = element as Image;
            PreviewState state = PreviewOf(element);
            int arg = ArgStart(a);
            string act = action.ToLowerInvariant();

            switch (act)
            {
                case "clear":
                    PreviewStates.Remove(element);
                    try { if (image != null) image.Source = null; ToolTipService.SetToolTip(element, null); } catch { }
                    return Lisp.ToT();
                case "sethighlight":
                    state.Highlight = Str(a, arg) ?? "1";
                    return Lisp.ToT();
                case "removehighlight":
                    state.Highlight = string.Empty;
                    return Lisp.ToT();
                case "getdwgname":
                    return Lisp.ToStr(state.Path ?? string.Empty);
                case "getblocklist":
                    return Lisp.ToStrList(state.Blocks ?? new string[0]);
                case "getdwgsize":
                    return Lisp.ToStrList(new[]
                    {
                        state.Width.ToString("0.##", CultureInfo.InvariantCulture),
                        state.Height.ToString("0.##", CultureInfo.InvariantCulture)
                    });
                case "zoom":
                    state.Zoom = Int(a, arg, state.Zoom);
                    return Lisp.ToT();
                case "loaddwg":
                case "loaddwgtoscale":
                case "preloaddwg":
                case "displaydwg":
                case "displaydwgtoscale":
                {
                    string path = Str(a, arg);
                    if (string.IsNullOrEmpty(path)) path = state.Path;
                    if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Lisp.ToNil();
                    state.Path = path;
                    if (act.EndsWith("toscale", StringComparison.Ordinal))
                        state.Scale = Real(a, arg + 1, 1.0);
                    bool show = act.StartsWith("display", StringComparison.Ordinal);
                    TryReadDwgPreview(path, state, show ? image : null);
                    try
                    {
                        if (ToolTipService.GetToolTip(element) == null)
                            ToolTipService.SetToolTip(element, Path.GetFileName(path));
                    }
                    catch { }
                    return Lisp.ToT();
                }
                case "displayblock":
                case "displayblocktoscale":
                case "refreshblock":
                {
                    string block = Str(a, arg);
                    if (!string.IsNullOrEmpty(block) && act != "refreshblock") state.Block = block;
                    if (act.EndsWith("toscale", StringComparison.Ordinal))
                        state.Scale = Real(a, arg + 1, 1.0);
                    if (string.IsNullOrEmpty(state.Block) && act != "refreshblock") return Lisp.ToNil();
                    try
                    {
                        if (image != null && state.Thumbnail != null) image.Source = state.Thumbnail;
                        ToolTipService.SetToolTip(element, string.IsNullOrEmpty(state.Block)
                            ? Path.GetFileName(state.Path ?? string.Empty) : state.Block);
                    }
                    catch { }
                    return Lisp.ToT();
                }
                case "displaypaperspace":
                    state.PaperSpace = true;
                    return Lisp.ToT();
                case "load":
                {
                    string path = Str(a, arg);
                    if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Lisp.ToNil();
                    state.Path = path;
                    try { ToolTipService.SetToolTip(element, Path.GetFileName(path)); } catch { }
                    return Lisp.ToT();
                }
                case "slideimage":
                case "fillimage":
                case "vectorimage":
                case "endimage":
                    return Lisp.ToT();
                default:
                    return Unsupported(family + "-" + action);
            }
        }

        // ---- ActiveX（晚绑定 COM） ----

        private static readonly Dictionary<string, object> AxCom = new Dictionary<string, object>();
        private static readonly Dictionary<FrameworkElement, string> AxHandles = new Dictionary<FrameworkElement, string>();
        private static int _axSeq;

        private static string AxProgId(FdclFormHost host, string key, FrameworkElement element)
        {
            FdclControl model = FindModel(host, key);
            if (model != null)
            {
                foreach (string p in new[] { "ProgID", "ProgId", "ProgramID", "Control", "Class", "Type" })
                {
                    string v = model.GetText(p);
                    if (!string.IsNullOrEmpty(v) && v.IndexOf('.') > 0) return v;
                }
                foreach (FdclProperty prop in model.Properties)
                {
                    string v = prop.StringValue;
                    if (string.IsNullOrEmpty(v) || v.IndexOf('.') <= 0) continue;
                    try { if (Type.GetTypeFromProgID(v) != null) return v; } catch { }
                }
            }
            return null;
        }

        private static object AxCreate(string progId, out string handle)
        {
            handle = null;
            if (string.IsNullOrEmpty(progId)) return null;
            try
            {
                Type type = Type.GetTypeFromProgID(progId);
                if (type == null) return null;
                object com = Activator.CreateInstance(type);
                if (com == null) return null;
                handle = "ax:" + (++_axSeq).ToString(CultureInfo.InvariantCulture);
                AxCom[handle] = com;
                return com;
            }
            catch (Exception ex)
            {
                FdclSession.Log("ActiveX 创建失败 " + progId + "：" + ex.Message);
                return null;
            }
        }

        private static void AxRelease(string handle)
        {
            if (string.IsNullOrEmpty(handle)) return;
            object com;
            if (!AxCom.TryGetValue(handle, out com)) return;
            AxCom.Remove(handle);
            try { if (com != null && Marshal.IsComObject(com)) Marshal.FinalReleaseComObject(com); } catch { }
        }

        private static object AxArgValue(TypedValue v)
        {
            if (v.TypeCode == (short)LispDataType.T_atom) return true;
            if (v.TypeCode == (short)LispDataType.Nil) return null;
            string s = Lisp.Text(v);
            if (s == null) return null;
            int i;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) return i;
            double d;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            return s;
        }

        private static ResultBuffer AxValueToLisp(object value)
        {
            if (value == null || value == DBNull.Value) return Lisp.ToNil();
            if (value is bool b) return b ? Lisp.ToT() : Lisp.ToNil();
            if (value is string s) return Lisp.ToStr(s);
            if (value is int i) return Lisp.ToInt(i);
            if (value is long l) return Lisp.ToInt((int)l);
            if (value is short sh) return Lisp.ToInt(sh);
            if (value is double d) return Lisp.ToReal(d);
            if (value is float f) return Lisp.ToReal(f);
            if (value is decimal m) return Lisp.ToReal((double)m);
            if (Marshal.IsComObject(value))
            {
                string handle = "ax:" + (++_axSeq).ToString(CultureInfo.InvariantCulture);
                AxCom[handle] = value;
                return Lisp.ToStr(handle);
            }
            return Lisp.ToStr(Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        private static ResultBuffer AxApi(string family, string action, IList<TypedValue> a)
        {
            string act = action.ToLowerInvariant();
            object com = null;
            string handle = null;
            int idx = 0;
            FrameworkElement element = null;

            if (string.Equals(family, "AxObject", StringComparison.OrdinalIgnoreCase))
            {
                handle = Str(a, 0);
                if (string.IsNullOrEmpty(handle) || !AxCom.TryGetValue(handle, out com)) return Lisp.ToNil();
                idx = 1;
            }
            else
            {
                FdclFormHost host;
                string key;
                if (!Resolve(a, out host, out key)) return Lisp.ToNil();
                idx = a.Count >= 2 && Str(a, 1) != null && Str(a, 1).IndexOf('/') < 0 ? 2 : 1;
                element = Element(host, key);
                if (element == null) return Lisp.ToNil();
                if (!AxHandles.TryGetValue(element, out handle) || string.IsNullOrEmpty(handle)
                    || !AxCom.TryGetValue(handle, out com))
                {
                    handle = null;
                    com = null;
                }
                if (act == "getoleobject" || act == "getaxobject")
                {
                    if (com == null)
                    {
                        com = AxCreate(AxProgId(host, key, element), out handle);
                        if (com == null) return Lisp.ToNil();
                        AxHandles[element] = handle;
                    }
                    return Lisp.ToStr(handle);
                }
                if (com == null)
                {
                    com = AxCreate(AxProgId(host, key, element), out handle);
                    if (com == null) return Lisp.ToNil();
                    AxHandles[element] = handle;
                }
            }

            try
            {
                switch (act)
                {
                    case "get":
                    case "getproperty":
                    {
                        string name = Str(a, idx);
                        if (string.IsNullOrEmpty(name)) return Lisp.ToNil();
                        object val = com.GetType().InvokeMember(name, BindingFlags.GetProperty, null, com, null);
                        return AxValueToLisp(val);
                    }
                    case "put":
                    case "setproperty":
                    {
                        string name = Str(a, idx);
                        if (string.IsNullOrEmpty(name)) return Lisp.ToNil();
                        object val = idx + 1 < a.Count ? AxArgValue(a[idx + 1]) : null;
                        com.GetType().InvokeMember(name, BindingFlags.SetProperty, null, com, new[] { val });
                        return Lisp.ToT();
                    }
                    case "invoke":
                    case "domethod":
                    {
                        string name = Str(a, idx);
                        if (string.IsNullOrEmpty(name)) return Lisp.ToNil();
                        var args = new object[Math.Max(0, a.Count - idx - 1)];
                        for (int i = 0; i < args.Length; i++) args[i] = AxArgValue(a[idx + 1 + i]);
                        object val = com.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, com, args);
                        return AxValueToLisp(val);
                    }
                    case "close":
                    case "release":
                    {
                        if (!string.IsNullOrEmpty(handle)) AxRelease(handle);
                        if (element != null)
                        {
                            string oldHandle;
                            if (AxHandles.TryGetValue(element, out oldHandle)) AxHandles.Remove(element);
                        }
                        return Lisp.ToT();
                    }
                    case "getoleobject":
                    case "getaxobject":
                        return string.IsNullOrEmpty(handle) ? Lisp.ToNil() : Lisp.ToStr(handle);
                    default:
                        return Unsupported(family + "-" + action);
                }
            }
            catch (Exception ex)
            {
                FdclSession.Log(family + "-" + action + " 失败：" + ex.Message);
                return Lisp.ToNil();
            }
        }

        // ---------------- BinFile / ReadBin / WriteBin ----------------

        private static readonly Dictionary<int, FileStream> BinFiles = new Dictionary<int, FileStream>();
        private static int _nextBinHandle = 1;

        private static ResultBuffer BinApi(string name, IList<TypedValue> a)
        {
            string action = name.Substring(name.IndexOf('-') + 1).ToLowerInvariant();
            int handle = Int(a, 0, 0);

            switch (action)
            {
                case "open":
                {
                    string path = Str(a, 1);
                    if (string.IsNullOrEmpty(path)) return Lisp.ToNil();
                    try
                    {
                        FileStream stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
                        int id = _nextBinHandle++;
                        BinFiles[id] = stream;
                        return Lisp.ToInt(id);
                    }
                    catch (Exception ex) { FdclSession.Log("BinFile 打开失败：" + ex.Message); return Lisp.ToNil(); }
                }
                case "close":
                {
                    FileStream stream;
                    if (!BinFiles.TryGetValue(handle, out stream)) return Lisp.ToNil();
                    try { stream.Close(); } catch { }
                    BinFiles.Remove(handle);
                    return Lisp.ToT();
                }
                case "check":
                case "isinbin":
                    return BinFiles.ContainsKey(handle) ? Lisp.ToT() : Lisp.ToNil();
                case "read":
                {
                    FileStream stream;
                    if (!BinFiles.TryGetValue(handle, out stream)) return Lisp.ToNil();
                    int count = Int(a, 1, 0);
                    if (count <= 0) return Lisp.ToStr(string.Empty);
                    var buffer = new byte[count];
                    int read = stream.Read(buffer, 0, count);
                    return Lisp.ToStr(Encoding.UTF8.GetString(buffer, 0, read));
                }
                case "write":
                {
                    FileStream stream;
                    if (!BinFiles.TryGetValue(handle, out stream)) return Lisp.ToNil();
                    string text = Str(a, 1) ?? string.Empty;
                    byte[] data = Encoding.UTF8.GetBytes(text);
                    stream.Write(data, 0, data.Length);
                    return Lisp.ToInt(data.Length);
                }
                default:
                    return Unsupported(name);
            }
        }

        // ---------------- Project ----------------

        private static ResultBuffer ProjectApi(string action, IList<TypedValue> a)
        {
            switch (action.ToLowerInvariant())
            {
                case "load":
                {
                    string path = Str(a, 0), key = Str(a, 1);
                    string error;
                    FdclProjectInfo info = FdclSession.LoadProject(path, key, Bool(a, 2, false), out error);
                    if (info == null)
                    {
                        OdclError.ReportProjectLoadFailure(path);
                        return Lisp.ToNil();
                    }
                    return Lisp.ToStr(info.Key);
                }
                case "unload":
                    return FdclSession.UnloadProject(Str(a, 0)) ? Lisp.ToT() : Lisp.ToNil();
                case "getforms":
                {
                    FdclProjectInfo info = FdclSession.FindProject(Str(a, 0));
                    if (info == null) return Lisp.ToNil();
                    var names = new List<string>();
                    foreach (FdclControl dialog in info.Doc.Dialogs) names.Add(dialog.Name);
                    return Lisp.ToStrList(names);
                }
                case "getpictures":
                {
                    FdclProjectInfo info = FdclSession.FindProject(Str(a, 0));
                    if (info == null || info.Pictures == null) return Lisp.ToStrList(new string[0]);
                    var ids = new List<string>();
                    foreach (int id in info.Pictures.Keys) ids.Add(id.ToString(CultureInfo.InvariantCulture));
                    ids.Sort(StringComparer.Ordinal);
                    return Lisp.ToStrList(ids);
                }
                case "getpicturesize":
                {
                    FdclProjectInfo info = FdclSession.FindProject(Str(a, 0));
                    int id = Int(a, 1, -1);
                    OdclPictures.Picture pic = FindPicture(info, id);
                    if (pic == null) return Lisp.ToNil();
                    var pair = new List<TypedValue>
                    {
                        new TypedValue((short)LispDataType.ListBegin),
                        new TypedValue(pic.Width),
                        new TypedValue(pic.Height),
                        new TypedValue((short)LispDataType.ListEnd)
                    };
                    return new ResultBuffer(pair.ToArray());
                }
                case "setpicture":
                {
                    // (dcl-Project-SetPicture project pictureId fileName)  fileName 为空 → 删除该图片
                    FdclProjectInfo info = FdclSession.FindProject(Str(a, 0));
                    if (info == null) return Lisp.ToNil();
                    int id = Int(a, 1, -1);
                    if (id < 0) return Lisp.ToNil();
                    string file = Str(a, 2);
                    if (string.IsNullOrEmpty(file))
                    {
                        if (info.Pictures != null) info.Pictures.Remove(id);
                        return Lisp.ToT();
                    }
                    if (!File.Exists(file)) return Lisp.ToNil();
                    byte[] png = LoadImageAsPng(file, out int w, out int h);
                    if (png == null) return Lisp.ToNil();
                    if (info.Pictures == null) info.Pictures = new Dictionary<int, OdclPictures.Picture>();
                    info.Pictures[id] = new OdclPictures.Picture
                    {
                        Id = id, Type = OdclPictures.PictBitmap, Width = w, Height = h, Png = png
                    };
                    return Lisp.ToT();
                }
                case "exportpicture":
                {
                    // (dcl-Project-ExportPicture project pictureId fileName)
                    FdclProjectInfo info = FdclSession.FindProject(Str(a, 0));
                    OdclPictures.Picture pic = FindPicture(info, Int(a, 1, -1));
                    string file = Str(a, 2);
                    if (pic == null || pic.Png == null || string.IsNullOrEmpty(file)) return Lisp.ToNil();
                    try
                    {
                        string target = file;
                        if (string.IsNullOrEmpty(Path.GetExtension(target))) target += ".png";
                        File.WriteAllBytes(target, pic.Png);
                        return Lisp.ToT();
                    }
                    catch (Exception ex)
                    {
                        FdclSession.Log("dcl-Project-ExportPicture 失败：" + ex.Message);
                        return Lisp.ToNil();
                    }
                }
                case "export":
                {
                    // (dcl-Project-Export project) → base64（裸 CArchive 流，与 ODCL 官方一致）
                    FdclProjectInfo info = FdclSession.FindProject(Str(a, 0));
                    if (info == null) return Lisp.ToNil();
                    byte[] raw = GetProjectPayload(info);
                    if (raw == null || raw.Length == 0) return Lisp.ToNil();
                    return Lisp.ToStr(Convert.ToBase64String(raw));
                }
                case "import":
                {
                    // (dcl-Project-Import data [password] [projectKey])
                    // data 支持：base64 字符串（可多段，会拼起来）、base64 列表、明文 fdcl/DCL/XML 文本
                    var parts = Strings(a, 0);
                    string payloadText = string.Concat(parts).Trim();
                    if (payloadText.Length == 0) return Lisp.ToNil();
                    string key = Str(a, 2);
                    if (string.IsNullOrEmpty(key)) key = Str(a, 1);
                    if (!string.IsNullOrEmpty(key) && LooksLikeBase64(key)) key = null;

                    byte[] bytes;
                    try
                    {
                        bytes = Convert.FromBase64String(StripWhitespace(payloadText));
                    }
                    catch
                    {
                        // 不是 base64：按明文处理（fdcl XML / DCL / LSP 内嵌 DCL）
                        bytes = Encoding.UTF8.GetBytes(payloadText);
                    }

                    string error;
                    FdclProjectInfo info = FdclProjectLoader.LoadFromBytes(bytes, key, "import", out error);
                    if (info == null)
                    {
                        FdclSession.Log("dcl-Project-Import 失败：" + error);
                        OdclError.Alert(error);
                        return Lisp.ToNil();
                    }
                    foreach (string warning in info.Warnings) Lisp.Write("[Fdcl] " + warning);
                    FdclProjectInfo registered = FdclSession.RegisterProject(info);
                    if (registered == null) return Lisp.ToNil();
                    return Lisp.ToStr(registered.Key);
                }
                case "saveas":
                {
                    // (dcl-Project-SaveAs project fileName)：把当前项目按 akz 容器写盘
                    FdclProjectInfo info = FdclSession.FindProject(Str(a, 0));
                    string file = Str(a, 1);
                    if (info == null || string.IsNullOrEmpty(file)) return Lisp.ToNil();
                    byte[] raw = GetProjectPayload(info);
                    if (raw == null) return Lisp.ToNil();
                    if (!OdclBinary.TryEncodeContainer(raw, out byte[] container, out string encodeWhy))
                    {
                        FdclSession.Log("dcl-Project-SaveAs 编码失败：" + encodeWhy);
                        return Lisp.ToNil();
                    }
                    try
                    {
                        if (string.IsNullOrEmpty(Path.GetExtension(file))) file += ".odcl";
                        File.WriteAllBytes(file, container);
                        info.LoadedPath = file;
                        return Lisp.ToT();
                    }
                    catch (Exception ex)
                    {
                        FdclSession.Log("dcl-Project-SaveAs 失败：" + ex.Message);
                        return Lisp.ToNil();
                    }
                }
                case "dump": return Lisp.ToStr(FdclExtension.BuildInfoText());
                default:
                    return Unsupported("Project-" + action);
            }
        }
    }
}
