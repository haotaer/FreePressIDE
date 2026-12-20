using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
// 平台命名空间（Autodesk.AutoCAD / ZwSoft.ZwCAD / Gssoft.Gscad）由 PlatformUsings.cs 统一映射。

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// ResultBuffer 读写助手。
    ///
    /// 约定：所有 fdcl:* 函数对外只认「字符串路径」：
    ///   "Proj/Form"、"Proj/Form/TileKey"、项目键名、文件路径。
    /// 老 ODCL 写法里的裸符号（InitForm/Initodcl）由 LISP 垫片
    /// （Fdcl.bootstrap.lsp）先绑定成字符串再传进来，.NET 侧不再处理符号。
    /// </summary>
    internal static class Lisp
    {
        public static TypedValue[] Arr(ResultBuffer args)
        {
            return args != null ? args.AsArray() : new TypedValue[0];
        }

        public static TypedValue Arg(ResultBuffer args, int index)
        {
            TypedValue[] a = Arr(args);
            return index >= 0 && index < a.Length ? a[index] : new TypedValue((int)LispDataType.Nil);
        }

        /// <summary>
        /// 跳过 index 处的整个实参（列表会一直跳过它的 ListEnd），返回下一个实参的位置。
        /// 取「列表后面的那个参数」时必须用它：列表在 ResultBuffer 里占多个 TypedValue，
        /// 直接 index+1 会落在 ListBegin 上。
        /// </summary>
        public static int SkipValue(ResultBuffer args, int index)
        {
            TypedValue[] a = Arr(args);
            if (index < 0 || index >= a.Length) return index;
            if (a[index].TypeCode != (short)LispDataType.ListBegin) return index + 1;

            int depth = 0;
            for (int i = index; i < a.Length; i++)
            {
                short code = a[i].TypeCode;
                if (code == (short)LispDataType.ListBegin) depth++;
                else if (code == (short)LispDataType.ListEnd)
                {
                    depth--;
                    if (depth == 0) return i + 1;
                }
            }
            return a.Length;
        }

        public static bool IsNil(ResultBuffer args, int index)
        {
            TypedValue tv = Arg(args, index);
            if (tv.Value == null) return true;
            short code = tv.TypeCode;
            return code == (short)LispDataType.Nil || code == (short)LispDataType.None;
        }

        /// <summary>
        /// 取出第 index 个实参；若该实参是「单元素列表」（AutoCAD 会把 .NET 返回的
        /// ResultBuffer 包成 LIST，LISP 侧再回传时就会带进来），则自动拆到第一个标量。
        /// </summary>
        public static TypedValue Unwrap(ResultBuffer args, int index)
        {
            TypedValue[] a = Arr(args);
            if (index < 0 || index >= a.Length) return new TypedValue((int)LispDataType.Nil);
            TypedValue tv = a[index];
            if (tv.TypeCode != (short)LispDataType.ListBegin) return tv;
            for (int i = index + 1; i < a.Length; i++)
            {
                short code = a[i].TypeCode;
                if (code == (short)LispDataType.ListEnd) break;
                if (code == (short)LispDataType.ListBegin) continue;
                return a[i];
            }
            return new TypedValue((int)LispDataType.Nil);
        }

        public static string Text(ResultBuffer args, int index, string fallback = null)
        {
            if (index < 0) return fallback;
            TypedValue[] a = Arr(args);
            if (index >= a.Length) return fallback;
            string s = Text(Unwrap(args, index));
            return s == null ? fallback : s;
        }

        public static string Text(TypedValue tv)
        {
            if (tv.Value == null) return null;
            object v = tv.Value;
            string s = v as string;
            if (s != null) return s;
            if (v is double d) return d.ToString("0.############", CultureInfo.InvariantCulture);
            if (v is float f) return f.ToString("0.######", CultureInfo.InvariantCulture);
            if (v is int i) return i.ToString(CultureInfo.InvariantCulture);
            if (v is short sh) return sh.ToString(CultureInfo.InvariantCulture);
            if (v is long l) return l.ToString(CultureInfo.InvariantCulture);
            if (v is bool b) return b ? "T" : "nil";
            // 符号 / 对象引用等：退回 ToString，至少不抛
            try { return Convert.ToString(v, CultureInfo.InvariantCulture); }
            catch { return null; }
        }

        public static int Int(ResultBuffer args, int index, int fallback)
        {
            TypedValue[] a = Arr(args);
            if (index < 0 || index >= a.Length || a[index].Value == null) return fallback;
            object v = Unwrap(args, index).Value;
            if (v == null) return fallback;
            if (v is int i) return i;
            if (v is short s) return s;
            if (v is long l) return (int)l;
            if (v is double d) return (int)Math.Round(d);
            if (v is string str)
            {
                int parsed;
                if (int.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)) return parsed;
                double dv;
                if (double.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out dv)) return (int)Math.Round(dv);
            }
            return fallback;
        }

        public static double Real(ResultBuffer args, int index, double fallback)
        {
            TypedValue[] a = Arr(args);
            if (index < 0 || index >= a.Length || a[index].Value == null) return fallback;
            object v = Unwrap(args, index).Value;
            if (v == null) return fallback;
            if (v is double d) return d;
            if (v is int i) return i;
            if (v is short s) return s;
            if (v is long l) return l;
            if (v is string str)
            {
                double parsed;
                if (double.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)) return parsed;
            }
            return fallback;
        }

        /// <summary>尝试读取实数实参：数字或数字字符串都认，nil/非数字返回 false。</summary>
        public static bool TryReal(ResultBuffer args, int index, out double value)
        {
            value = 0;
            TypedValue[] a = Arr(args);
            if (index < 0 || index >= a.Length) return false;
            TypedValue tv = Unwrap(args, index);
            if (tv.Value == null || tv.TypeCode == (short)LispDataType.Nil) return false;
            if (tv.Value is double) { value = (double)tv.Value; return true; }
            if (tv.Value is int) { value = (int)tv.Value; return true; }
            if (tv.Value is short) { value = (short)tv.Value; return true; }
            if (tv.Value is long) { value = (long)tv.Value; return true; }
            string s = tv.Value as string;
            if (s != null)
            {
                double parsed;
                if (double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                {
                    value = parsed;
                    return true;
                }
            }
            return false;
        }

        public static bool Bool(ResultBuffer args, int index, bool fallback = false)
        {
            TypedValue[] a = Arr(args);
            if (index < 0 || index >= a.Length) return fallback;
            return Bool(Unwrap(args, index), fallback);
        }

        public static bool Bool(TypedValue tv, bool fallback)
        {
            if (tv.Value == null) return false;
            short code = tv.TypeCode;
            if (code == (short)LispDataType.Nil) return false;
            if (code == (short)LispDataType.T_atom) return true;
            object v = tv.Value;
            if (v is int i) return i != 0;
            if (v is short s) return s != 0;
            if (v is double d) return Math.Abs(d) > double.Epsilon;
            if (v is bool b) return b;
            string str = Text(tv);
            if (string.IsNullOrEmpty(str)) return fallback;
            str = str.Trim().ToUpperInvariant();
            return !(str == "NIL" || str == "0" || str == "FALSE" || str == "F");
        }

        /// <summary>
        /// 读一个「字符串数组」参数：既支持 LISP 列表 (list "a" "b")，
        /// 也支持单个用 \n 或 | 分隔的字符串（DCL list_box 习惯写法）。
        /// </summary>
        public static string[] StringList(ResultBuffer args, int index)
        {
            TypedValue[] a = Arr(args);
            if (index < 0 || index >= a.Length) return new string[0];

            // 列表：ListBegin ... ListEnd
            var items = new List<string>();
            bool inList = false;
            for (int i = index; i < a.Length; i++)
            {
                short code = a[i].TypeCode;
                if (code == (short)LispDataType.ListBegin) { inList = true; continue; }
                if (code == (short)LispDataType.ListEnd) break;
                if (!inList) break;
                string s = Text(a[i]);
                if (s != null) items.Add(s);
            }
            if (items.Count > 0) return items.ToArray();

            string raw = Text(a[index]);
            if (string.IsNullOrEmpty(raw)) return new string[0];
            return raw.Replace("\r\n", "\n").Replace('\r', '\n')
                      .Split(new[] { '\n', '|' }, StringSplitOptions.None);
        }

        public static ResultBuffer ToStr(string s)
        {
            return new ResultBuffer(new TypedValue((int)LispDataType.Text, s ?? string.Empty));
        }

        public static ResultBuffer ToInt(int i)
        {
            return new ResultBuffer(new TypedValue((int)LispDataType.Int32, i));
        }

        public static ResultBuffer ToReal(double d)
        {
            return new ResultBuffer(new TypedValue((int)LispDataType.Double, d));
        }

        public static ResultBuffer ToNil()
        {
            // 实测（AutoCAD 2025）：
            //   返回 null            → AutoLISP 得到真正的 nil；
            //   返回空 ResultBuffer   → AutoCAD 抛 eInvalidInput（命令行就是“ADS 请求错误”）；
            //   返回 Nil 型 TypedValue → 变成 (nil)，在 LISP 里是真值，会把 (if ...) 判断翻掉。
            return null;
        }

        public static ResultBuffer ToT()
        {
            return new ResultBuffer(new TypedValue((int)LispDataType.T_atom));
        }

        public static ResultBuffer ToStrList(IEnumerable<string> values)
        {
            var list = new List<TypedValue>();
            list.Add(new TypedValue((int)LispDataType.ListBegin));
            if (values != null)
            {
                foreach (string v in values)
                    list.Add(new TypedValue((int)LispDataType.Text, v ?? string.Empty));
            }
            list.Add(new TypedValue((int)LispDataType.ListEnd));
            return new ResultBuffer(list.ToArray());
        }

        /// <summary>关联表：每项一对 (key value)，用于快照/状态回传。</summary>
        public static ResultBuffer ToPairList(IEnumerable<KeyValuePair<string, string>> pairs)
        {
            var list = new List<TypedValue>();
            list.Add(new TypedValue((int)LispDataType.ListBegin));
            if (pairs != null)
            {
                foreach (KeyValuePair<string, string> p in pairs)
                {
                    list.Add(new TypedValue((int)LispDataType.ListBegin));
                    list.Add(new TypedValue((int)LispDataType.Text, p.Key ?? string.Empty));
                    list.Add(new TypedValue((int)LispDataType.Text, p.Value ?? string.Empty));
                    list.Add(new TypedValue((int)LispDataType.ListEnd));
                }
            }
            list.Add(new TypedValue((int)LispDataType.ListEnd));
            return new ResultBuffer(list.ToArray());
        }

        /// <summary>
        /// 任意嵌套列表：每项可为 string / int / double / bool / null，或 IEnumerable（递归成子表）。
        /// 供实体信息、图层清单等结构化结果使用。
        /// </summary>
        public static ResultBuffer ToNestedList(IEnumerable<object> items)
        {
            var list = new List<TypedValue>();
            list.Add(new TypedValue((int)LispDataType.ListBegin));
            AppendNodes(list, items);
            list.Add(new TypedValue((int)LispDataType.ListEnd));
            return new ResultBuffer(list.ToArray());
        }

        private static void AppendNodes(List<TypedValue> list, System.Collections.IEnumerable items)
        {
            if (items == null) return;
            foreach (object item in items)
            {
                if (item == null)
                {
                    list.Add(new TypedValue((int)LispDataType.Nil));
                    continue;
                }
                string s = item as string;
                if (s != null)
                {
                    list.Add(new TypedValue((int)LispDataType.Text, s));
                    continue;
                }
                if (item is bool)
                {
                    list.Add(new TypedValue((int)((bool)item ? LispDataType.T_atom : LispDataType.Nil)));
                    continue;
                }
                if (item is int)
                {
                    list.Add(new TypedValue((int)LispDataType.Int32, (int)item));
                    continue;
                }
                if (item is short)
                {
                    list.Add(new TypedValue((int)LispDataType.Int32, (int)(short)item));
                    continue;
                }
                if (item is long)
                {
                    list.Add(new TypedValue((int)LispDataType.Int32, (int)(long)item));
                    continue;
                }
                if (item is double)
                {
                    list.Add(new TypedValue((int)LispDataType.Double, (double)item));
                    continue;
                }
                if (item is float)
                {
                    list.Add(new TypedValue((int)LispDataType.Double, (double)(float)item));
                    continue;
                }
                System.Collections.IEnumerable en = item as System.Collections.IEnumerable;
                if (en != null)
                {
                    list.Add(new TypedValue((int)LispDataType.ListBegin));
                    AppendNodes(list, en);
                    list.Add(new TypedValue((int)LispDataType.ListEnd));
                    continue;
                }
                list.Add(new TypedValue((int)LispDataType.Text, Convert.ToString(item, CultureInfo.InvariantCulture)));
            }
        }

        /// <summary>把值统一成 LISP 结果：null→nil，int→Int32，double→Double，其它→字符串。</summary>
        public static ResultBuffer ToValue(object value)
        {
            if (value == null) return ToNil();
            if (value is int i) return ToInt(i);
            if (value is short s) return ToInt(s);
            if (value is bool b) return b ? ToT() : ToNil();
            if (value is double d) return ToReal(d);
            if (value is float f) return ToReal(f);
            return ToStr(Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        public static void Write(string message)
        {
            try
            {
                var doc = AcApp.DocumentManager.MdiActiveDocument;
                if (doc != null) doc.Editor.WriteMessage("\n" + message);
            }
            catch { }
        }
    }
}
