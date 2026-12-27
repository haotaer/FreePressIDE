using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
// 平台命名空间（Autodesk.AutoCAD / ZwSoft.ZwCAD / Gssoft.Gscad）由 PlatformUsings.cs 统一映射。

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// 与 CAD 文档互动的基础扩展原语（fdcl:cad-*）：
    ///   图档信息 / 系统变量 / 命令与 LISP 桥 / 命令行提示 / 选择集 /
    ///   实体查询与修改 / 创建基本图元 / 块插入 / 图层管理 / 视图缩放 / 保存。
    /// 全部基于三端一致的 ObjectARX 托管 API；无活动文档时返回 nil 并给出命令行提示，
    /// 不抛异常打断 LISP 流程。
    /// </summary>
    public static class FdclCadApi
    {
        private const string Tag = "[fdcl:cad] ";
        private const double Deg2Rad = Math.PI / 180.0;
        private const double Rad2Deg = 180.0 / Math.PI;

        // ================= 上下文与通用辅助 =================

        private static Document ActiveDoc()
        {
            try { return AcApp.DocumentManager.MdiActiveDocument; }
            catch { return null; }
        }

        private static ResultBuffer NoDoc()
        {
            Lisp.Write(Tag + "当前没有打开的图形文档");
            return Lisp.ToNil();
        }

        private static KeyValuePair<string, string> P(string key, string value)
        {
            return new KeyValuePair<string, string>(key, value ?? string.Empty);
        }

        private static string Fmt(double d)
        {
            if (d == 0) d = 0;   // 消掉 -0
            return d.ToString("0.############", CultureInfo.InvariantCulture);
        }

        private static string FmtPt(CadPoint3d p)
        {
            return Fmt(p.X) + "," + Fmt(p.Y) + "," + Fmt(p.Z);
        }

        private static string SysVarText(string name)
        {
            try
            {
                object v = AcApp.GetSystemVariable(name);
                if (v == null) return string.Empty;
                var d = v as IConvertible;
                if (v is double) return Fmt((double)v);
                if (d != null && (v is int || v is short || v is long || v is byte)) return Convert.ToString(v, CultureInfo.InvariantCulture);
                return Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty;
            }
            catch { return string.Empty; }
        }

        private static bool IsTruthy(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            string v = value.Trim().ToUpperInvariant();
            return v == "1" || v == "T" || v == "TRUE" || v == "YES" || v == "ON";
        }

        private static bool TryParseDouble(string text, out double value)
        {
            return double.TryParse((text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>解析 "x,y" 或 "x,y,z"（也接受空格/分号分隔）。</summary>
        internal static bool ParsePoint(string text, out double x, out double y, out double z)
        {
            x = y = z = 0;
            if (string.IsNullOrEmpty(text)) return false;
            string[] parts = text.Trim().Trim('(', ')').Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts.Length > 3) return false;
            if (!TryParseDouble(parts[0], out x)) return false;
            if (!TryParseDouble(parts[1], out y)) return false;
            if (parts.Length == 3 && !TryParseDouble(parts[2], out z)) return false;
            return true;
        }

        /// <summary>颜色：ACI 数字 0–256，或 ByLayer / ByBlock。</summary>
        internal static bool TryParseColor(string text, out short index)
        {
            index = 7;
            if (string.IsNullOrEmpty(text)) return false;
            string v = text.Trim();
            if (string.Equals(v, "ByLayer", StringComparison.OrdinalIgnoreCase)) { index = 256; return true; }
            if (string.Equals(v, "ByBlock", StringComparison.OrdinalIgnoreCase)) { index = 0; return true; }
            int parsed;
            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) && parsed >= 0 && parsed <= 256)
            {
                index = (short)parsed;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 简单通配：* 任意串、? 单字符，大小写不敏感（整串匹配）。
        /// 性能：大图里选择/查找会对每个实体反复调用它，不能像早先那样每次现拼正则 + Regex.IsMatch；
        /// 改成双指针回溯的线性匹配（与旧正则版语义一致：* / ? 不跨换行）。
        /// </summary>
        internal static bool WildcardMatch(string text, string pattern)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(pattern)) return false;
            int t = 0, p = 0, tl = text.Length, pl = pattern.Length;
            int starP = -1, starT = -1;
            while (t < tl)
            {
                if (p < pl && pattern[p] == '*')
                {
                    starP = p++;
                    starT = t;
                    continue;
                }
                char tc = text[t];
                bool matched = false;
                if (p < pl && tc != '\n')
                {
                    char pc = pattern[p];
                    matched = pc == '?' || pc == tc
                              || char.ToUpperInvariant(pc) == char.ToUpperInvariant(tc);
                }
                if (matched)
                {
                    p++;
                    t++;
                    continue;
                }
                // 失配：让最近一个 * 多吃一个字符再试（不跨换行）
                if (starP >= 0 && starT < tl && text[starT] != '\n')
                {
                    starT++;
                    t = starT;
                    p = starP + 1;
                    continue;
                }
                return false;
            }
            while (p < pl && pattern[p] == '*') p++;
            return p == pl;
        }

        /// <summary>逗号分隔通配式拆分缓存（同一过滤串在扫描大图时复用，免去逐实体 Split/Trim）。</summary>
        private static readonly Dictionary<string, string[]> PatternCache =
            new Dictionary<string, string[]>(StringComparer.Ordinal);

        private static string[] SplitPatterns(string filter)
        {
            string[] parts;
            lock (PatternCache)
            {
                if (PatternCache.TryGetValue(filter, out parts)) return parts;
            }
            var list = new List<string>();
            foreach (string raw in filter.Split(','))
            {
                string pattern = raw.Trim();
                if (pattern.Length > 0) list.Add(pattern);
            }
            parts = list.ToArray();
            lock (PatternCache)
            {
                if (PatternCache.Count >= 512) PatternCache.Clear();
                PatternCache[filter] = parts;
            }
            return parts;
        }

        private static readonly Dictionary<string, string> DxfAlias = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Line", "LINE" },
            { "Circle", "CIRCLE" },
            { "Arc", "ARC" },
            { "Ellipse", "ELLIPSE" },
            { "Spline", "SPLINE" },
            { "Polyline", "LWPOLYLINE" },
            { "DBText", "TEXT" },
            { "MText", "MTEXT" },
            { "BlockReference", "INSERT" },
            { "Hatch", "HATCH" },
            { "Leader", "LEADER" },
            { "Table", "ACAD_TABLE" },
            { "AttributeDefinition", "ATTDEF" },
            { "AttributeReference", "ATTRIB" },
            { "Xline", "XLINE" },
            { "Ray", "RAY" },
            { "Point", "POINT" },
            { "PolygonMesh", "POLYLINE" },
            { "Dimension", "DIMENSION" },
        };

        /// <summary>按逗号分隔的通配规则匹配实体类型名（同时认类名与 DXF 名）。</summary>
        internal static bool MatchesType(string typeName, string filter)
        {
            if (string.IsNullOrEmpty(filter) || filter.Trim() == "*") return true;
            if (string.IsNullOrEmpty(typeName)) return false;

            string dxf;
            DxfAlias.TryGetValue(typeName, out dxf);
            foreach (string pattern in SplitPatterns(filter))
            {
                if (WildcardMatch(typeName, pattern)) return true;
                if (!string.IsNullOrEmpty(dxf) && WildcardMatch(dxf, pattern)) return true;
            }
            return false;
        }

        private static ObjectId ResolveHandle(Database db, string handleText)
        {
            if (db == null || string.IsNullOrEmpty(handleText)) return ObjectId.Null;
            long raw;
            if (!long.TryParse(handleText.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out raw))
                return ObjectId.Null;
            try
            {
                CadHandle handle = new CadHandle(raw);
                return db.GetObjectId(false, handle, 0);
            }
            catch { return ObjectId.Null; }
        }

        private static List<ObjectId> ModelSpaceIds(Transaction tr, Database db)
        {
            var result = new List<ObjectId>();
            var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            var ms = (CadBlockTableRecord)tr.GetObject(bt[CadBlockTableRecord.ModelSpace], OpenMode.ForRead);
            foreach (ObjectId id in ms)
                result.Add(id);
            return result;
        }

        private static void SendCommand(Document doc, string command)
        {
            if (doc == null || string.IsNullOrEmpty(command)) return;
            string text = command.EndsWith("\n", StringComparison.Ordinal) ? command : command + "\n";
            try { doc.SendStringToExecute(text, true, false, false); }
            catch (Exception ex) { Lisp.Write(Tag + "发送命令失败：" + ex.Message); }
        }

        private static string TypeNameOf(Transaction tr, ObjectId id)
        {
            try
            {
                var obj = tr.GetObject(id, OpenMode.ForRead);
                return obj == null ? null : obj.GetType().Name;
            }
            catch { return null; }
        }

        /// <summary>comma 分隔的多个通配模式匹配（图层 / 文字过滤用）；空模式视为不限制。</summary>
        internal static bool MatchesList(string text, string patterns)
        {
            if (string.IsNullOrEmpty(patterns)) return true;
            if (text == null) return false;
            foreach (string pat in SplitPatterns(patterns))
            {
                if (WildcardMatch(text, pat)) return true;
            }
            return false;
        }

        /// <summary>解析 "key=value" 形式的过滤 / 配置参数（键转小写，值去首尾空白）。</summary>
        internal static bool TryParseKeyValue(string arg, out string key, out string value)
        {
            key = value = null;
            if (string.IsNullOrEmpty(arg)) return false;
            int eq = arg.IndexOf('=');
            if (eq <= 0 || eq >= arg.Length - 1) return false;
            key = arg.Substring(0, eq).Trim().ToLowerInvariant();
            value = arg.Substring(eq + 1).Trim();
            return key.Length > 0 && value.Length > 0;
        }

        /// <summary>布局空间 / 匿名块（* 开头）名称不允许当普通块创建或删除。</summary>
        internal static bool IsProtectedBlockName(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            return name.Trim().StartsWith("*", StringComparison.Ordinal);
        }

        /// <summary>
        /// 圆弧起止角规范化：度 → 弧度，起点落到 [0,360)，终点按逆时针展开（跨 0° 时自动 +360°）。
        /// 起止相同视为整圆 360°。
        /// </summary>
        internal static bool TryNormalizeArcAngles(double startDeg, double endDeg, out double startRad, out double endRad)
        {
            startRad = endRad = 0;
            if (double.IsNaN(startDeg) || double.IsNaN(endDeg)
                || double.IsInfinity(startDeg) || double.IsInfinity(endDeg))
                return false;
            double s = startDeg % 360.0;
            if (s < 0) s += 360.0;
            double span = endDeg - startDeg;
            span %= 360.0;
            if (span <= 0) span += 360.0;
            startRad = s * Deg2Rad;
            endRad = (s + span) * Deg2Rad;
            return true;
        }

        /// <summary>区分「没传该参数」与「显式传了 nil」的可选布尔参数。</summary>
        private static bool OptionalBool(ResultBuffer args, int index, bool fallback)
        {
            if (index < 0 || index >= Lisp.Arr(args).Length) return fallback;
            return Lisp.Bool(args, index, fallback);
        }

        private static string EntityText(CadDBObject obj)
        {
            var dt = obj as CadDBText;
            if (dt != null) return dt.TextString;
            var mt = obj as CadMText;
            if (mt != null)
            {
                try { return mt.Text ?? mt.Contents; }
                catch { return mt.Contents; }
            }
            var at = obj as CadAttributeReference;
            if (at != null) return at.TextString;
            var br = obj as CadBlockReference;
            if (br != null) return br.Name;
            return null;
        }

        /// <summary>在事务内把实体克隆（可选变换）追加到它原来的属主块，返回新句柄；失败返回 null。</summary>
        private static string AppendClone(Transaction tr, Entity source, CadMatrix3d? transform)
        {
            if (source == null) return null;
            Entity clone = null;
            try
            {
                clone = source.Clone() as Entity;
                if (clone == null) return null;
                if (transform.HasValue) clone.TransformBy(transform.Value);
                var owner = tr.GetObject(source.OwnerId, OpenMode.ForWrite) as CadBlockTableRecord;
                if (owner == null) { clone.Dispose(); return null; }
                ObjectId id = owner.AppendEntity(clone);
                tr.AddNewlyCreatedDBObject(clone, true);
                return id.Handle.ToString();
            }
            catch
            {
                try { if (clone != null) clone.Dispose(); } catch { }
                return null;
            }
        }

        /// <summary>遍历模型空间 / 各布局图纸空间（Paper）的实体 Id。</summary>
        private static void CollectSpaceIds(Transaction tr, Database db, string space, List<ObjectId> target)
        {
            bool wantModel = space != "paper";
            bool wantPaper = space != "model";
            if (wantModel)
            {
                try { target.AddRange(ModelSpaceIds(tr, db)); }
                catch { }
            }
            if (!wantPaper) return;
            try
            {
                var dict = (CadDBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                foreach (DictionaryEntry entry in dict)
                {
                    var layout = tr.GetObject((ObjectId)entry.Value, OpenMode.ForRead) as CadLayout;
                    if (layout == null || layout.ModelType) continue;
                    var btr = tr.GetObject(layout.BlockTableRecordId, OpenMode.ForRead) as CadBlockTableRecord;
                    if (btr == null) continue;
                    foreach (ObjectId id in btr) target.Add(id);
                }
            }
            catch { }
        }

        private static int CountModelSpace(Database db)
        {
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                int count = ModelSpaceIds(tr, db).Count;
                tr.Commit();
                return count;
            }
        }

        // ================= 文档信息 / 系统变量 =================

        /// <summary>(fdcl:cad-info) → 关联表：图名、路径、产品、版本、当前图层、单位、图元数、范围。</summary>
        [LispFunction("fdcl:cad-info")]
        public static ResultBuffer CadInfo(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();

                var pairs = new List<KeyValuePair<string, string>>();
                try { pairs.Add(P("name", doc.Name)); } catch { }
                try { pairs.Add(P("path", doc.Database.Filename ?? string.Empty)); } catch { }
                try { pairs.Add(P("dwgname", SysVarText("DWGNAME"))); } catch { }
                try { pairs.Add(P("dwgprefix", SysVarText("DWGPREFIX"))); } catch { }
                try { pairs.Add(P("version", SysVarText("ACADVER"))); } catch { }
                try { pairs.Add(P("product", Convert.ToString(AcApp.Version, CultureInfo.InvariantCulture))); } catch { }
                try { pairs.Add(P("layer", SysVarText("CLAYER"))); } catch { }
                try { pairs.Add(P("units", SysVarText("INSUNITS"))); } catch { }
                try { pairs.Add(P("docs", CountOpenDocs().ToString(CultureInfo.InvariantCulture))); } catch { }
                try { pairs.Add(P("entities", CountModelSpace(doc.Database).ToString(CultureInfo.InvariantCulture))); } catch { }
                try
                {
                    string ext = ModelExtents(doc.Database);
                    if (!string.IsNullOrEmpty(ext)) pairs.Add(P("extents", ext));
                }
                catch { }
                return Lisp.ToPairList(pairs);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-info", ex);
        }
    }

        private static List<string> DocNames()
        {
            var names = new List<string>();
            try
            {
                foreach (Document d in AcApp.DocumentManager)
                {
                    if (d != null) names.Add(d.Name ?? string.Empty);
                }
            }
            catch { }
            return names;
        }

        private static int CountOpenDocs()
        {
            int count = 0;
            try { foreach (Document d in AcApp.DocumentManager) { if (d != null) count++; } }
            catch { }
            return count;
        }

        private static string ModelExtents(Database db)
        {
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            bool any = false;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in ModelSpaceIds(tr, db))
                {
                    try
                    {
                        var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (ent == null) continue;
                        var ext = ent.GeometricExtents;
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
            if (!any) return string.Empty;
            return Fmt(minX) + "," + Fmt(minY) + "," + Fmt(maxX) + "," + Fmt(maxY);
        }

        /// <summary>(fdcl:cad-var "CLAYER") → 系统变量值（数字返回数值，其它返回字符串）。</summary>
        [LispFunction("fdcl:cad-var")]
        public static ResultBuffer CadGetVar(ResultBuffer args)
        {
        try
        {

                string name = Lisp.Text(args, 0, null);
                if (string.IsNullOrEmpty(name)) return Lisp.ToNil();
                try
                {
                    object v = AcApp.GetSystemVariable(name.Trim());
                    return v == null ? Lisp.ToNil() : Lisp.ToValue(v);
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "读取系统变量失败：" + name + "（" + ex.Message + "）");
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-var", ex);
        }
    }

        /// <summary>(fdcl:cad-setvar "CLAYER" "0") → T / nil。</summary>
        [LispFunction("fdcl:cad-setvar")]
        public static ResultBuffer CadSetVar(ResultBuffer args)
        {
        try
        {

                string name = Lisp.Text(args, 0, null);
                if (string.IsNullOrEmpty(name) || Lisp.IsNil(args, 1)) return Lisp.ToNil();
                object value = Lisp.Arg(args, 1).Value;
                if (value == null) value = string.Empty;
                // 系统变量对数值类型敏感：能解析成数字就按数字传
                string text = Convert.ToString(value, CultureInfo.InvariantCulture);
                object payload = value;
                int i;
                double d;
                if (value is string)
                {
                    if (int.TryParse((string)value, NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) payload = i;
                    else if (double.TryParse((string)value, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) payload = d;
                    else payload = value;
                }
                try
                {
                    AcApp.SetSystemVariable(name.Trim(), payload);
                    return Lisp.ToT();
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "设置系统变量失败：" + name + "=" + text + "（" + ex.Message + "）");
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-setvar", ex);
        }
    }

        /// <summary>(fdcl:cad-docs) → 已打开图形名列表。</summary>
        [LispFunction("fdcl:cad-docs")]
        public static ResultBuffer CadDocs(ResultBuffer args)
        {
        try
        {

                return Lisp.ToStrList(DocNames());
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-docs", ex);
        }
    }

        /// <summary>(fdcl:cad-switch "图名") → 切换活动文档，返回 T / nil。</summary>
        [LispFunction("fdcl:cad-switch")]
        public static ResultBuffer CadSwitch(ResultBuffer args)
        {
        try
        {

                string name = Lisp.Text(args, 0, null);
                if (string.IsNullOrEmpty(name)) return Lisp.ToNil();
                try
                {
                    string target = name.Trim();
                    foreach (Document d in AcApp.DocumentManager)
                    {
                        if (d == null) continue;
                        if (string.Equals(d.Name, target, StringComparison.OrdinalIgnoreCase))
                        {
                            AcApp.DocumentManager.MdiActiveDocument = d;
                            return Lisp.ToT();
                        }
                    }
                    Lisp.Write(Tag + "找不到图形文档：" + target);
                    return Lisp.ToNil();
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "切换文档失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-switch", ex);
        }
    }

        // ================= 命令行 / LISP 桥 / 视图 =================

        /// <summary>(fdcl:cad-echo "文本") → 写到命令历史行。</summary>
        [LispFunction("fdcl:cad-echo")]
        public static ResultBuffer CadEcho(ResultBuffer args)
        {
        try
        {

                string text = Lisp.Text(args, 0, string.Empty) ?? string.Empty;
                Lisp.Write(text);
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-echo", ex);
        }
    }

        /// <summary>(fdcl:cad-command "_.LINE 0,0 10,10 ") → 把命令串送到 CAD 命令行执行。</summary>
        [LispFunction("fdcl:cad-command")]
        public static ResultBuffer CadCommand(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string command = Lisp.Text(args, 0, null);
                if (string.IsNullOrEmpty(command)) return Lisp.ToNil();
                SendCommand(doc, command);
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-command", ex);
        }
    }

        /// <summary>(fdcl:cad-lisp "(setvar \"CLAYER\" \"0\")") → 在 CAD 里求值 AutoLISP 表达式。</summary>
        [LispFunction("fdcl:cad-lisp")]
        public static ResultBuffer CadLisp(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string expr = Lisp.Text(args, 0, null);
                if (string.IsNullOrEmpty(expr)) return Lisp.ToNil();
                SendCommand(doc, expr);
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-lisp", ex);
        }
    }

        /// <summary>(fdcl:cad-regen) / (fdcl:cad-zoom "extents" | "all" | "window" x1 y1 x2 y2 | "scale" f | "object" 句柄 | "previous")。</summary>
        [LispFunction("fdcl:cad-zoom")]
        public static ResultBuffer CadZoom(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string mode = (Lisp.Text(args, 0, "extents") ?? "extents").Trim().ToLowerInvariant();
                switch (mode)
                {
                    case "extents":
                    case "e":
                        SendCommand(doc, "_.ZOOM\n_E\n");
                        return Lisp.ToT();
                    case "all":
                    case "a":
                        SendCommand(doc, "_.ZOOM\n_A\n");
                        return Lisp.ToT();
                    case "previous":
                    case "prev":
                    case "p":
                        SendCommand(doc, "_.ZOOM\n_P\n");
                        return Lisp.ToT();
                    case "window":
                    case "w":
                    {
                        double x1, y1, x2, y2;
                        if (!Lisp.TryReal(args, 1, out x1) || !Lisp.TryReal(args, 2, out y1)
                            || !Lisp.TryReal(args, 3, out x2) || !Lisp.TryReal(args, 4, out y2))
                            return Lisp.ToNil();
                        SendCommand(doc, "_.ZOOM\n_W\n" + Fmt(x1) + "," + Fmt(y1) + "\n" + Fmt(x2) + "," + Fmt(y2) + "\n");
                        return Lisp.ToT();
                    }
                    case "scale":
                    case "s":
                    {
                        double factor;
                        if (!Lisp.TryReal(args, 1, out factor) || factor <= 0) return Lisp.ToNil();
                        SendCommand(doc, "_.ZOOM\n" + Fmt(factor) + "x\n");
                        return Lisp.ToT();
                    }
                    case "object":
                    case "o":
                    {
                        string handle = Lisp.Text(args, 1, null);
                        if (string.IsNullOrEmpty(handle)) return Lisp.ToNil();
                        SendCommand(doc, "_.ZOOM\n_O\n(handent \"" + handle.Trim().Replace("\"", "") + "\")\n\n");
                        return Lisp.ToT();
                    }
                    default:
                        return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-zoom", ex);
        }
    }

        /// <summary>(fdcl:cad-regen) → 重生成图形。</summary>
        [LispFunction("fdcl:cad-regen")]
        public static ResultBuffer CadRegen(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                SendCommand(doc, "_.REGEN\n");
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-regen", ex);
        }
    }

        /// <summary>(fdcl:cad-undo "begin" | "end" | "mark" | "back") → 撤销分组。</summary>
        [LispFunction("fdcl:cad-undo")]
        public static ResultBuffer CadUndo(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string mode = (Lisp.Text(args, 0, "mark") ?? "mark").Trim().ToLowerInvariant();
                switch (mode)
                {
                    case "begin": SendCommand(doc, "_.UNDO\n_BEGIN\n"); return Lisp.ToT();
                    case "end": SendCommand(doc, "_.UNDO\n_END\n"); return Lisp.ToT();
                    case "back": SendCommand(doc, "_.UNDO\n_BACK\n"); return Lisp.ToT();
                    case "mark": SendCommand(doc, "_.UNDO\n_MARK\n"); return Lisp.ToT();
                    default: return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-undo", ex);
        }
    }

        /// <summary>(fdcl:cad-save) → 对已有文件名的图形执行 QSAVE。</summary>
        [LispFunction("fdcl:cad-save")]
        public static ResultBuffer CadSave(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                try
                {
                    if (string.IsNullOrEmpty(doc.Database.Filename))
                    {
                        Lisp.Write(Tag + "当前图形尚未保存过文件，请先在 CAD 里另存为");
                        return Lisp.ToNil();
                    }
                }
                catch { }
                SendCommand(doc, "_.QSAVE\n");
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-save", ex);
        }
    }

        // ================= 命令行交互提示 =================

        /// <summary>(fdcl:cad-getstring "提示") → 用户输入字符串 / nil（取消）。</summary>
        [LispFunction("fdcl:cad-getstring")]
        public static ResultBuffer CadGetString(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string prompt = Lisp.Text(args, 0, "输入") ?? "输入";
                try
                {
                    var opt = new PromptStringOptions("\n" + prompt + ": ");
                    opt.AllowSpaces = true;
                    var res = doc.Editor.GetString(opt);
                    if (res.Status != PromptStatus.OK) return Lisp.ToNil();
                    return Lisp.ToStr(res.StringResult ?? string.Empty);
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "输入提示失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-getstring", ex);
        }
    }

        /// <summary>(fdcl:cad-getpoint "提示") → "x,y,z" / nil（取消）。</summary>
        [LispFunction("fdcl:cad-getpoint")]
        public static ResultBuffer CadGetPoint(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string prompt = Lisp.Text(args, 0, "拾取点") ?? "拾取点";
                try
                {
                    var opt = new PromptPointOptions("\n" + prompt + ": ");
                    var res = doc.Editor.GetPoint(opt);
                    if (res.Status != PromptStatus.OK) return Lisp.ToNil();
                    return Lisp.ToStr(FmtPt(res.Value));
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "拾取点失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-getpoint", ex);
        }
    }

        /// <summary>(fdcl:cad-getreal "提示") → 用户输入实数 / nil。</summary>
        [LispFunction("fdcl:cad-getreal")]
        public static ResultBuffer CadGetReal(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string prompt = Lisp.Text(args, 0, "输入数值") ?? "输入数值";
                try
                {
                    var opt = new PromptDoubleOptions("\n" + prompt + ": ");
                    var res = doc.Editor.GetDouble(opt);
                    if (res.Status != PromptStatus.OK) return Lisp.ToNil();
                    return Lisp.ToReal(res.Value);
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "数值提示失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-getreal", ex);
        }
    }

        /// <summary>(fdcl:cad-getint "提示") → 用户输入整数 / nil。</summary>
        [LispFunction("fdcl:cad-getint")]
        public static ResultBuffer CadGetInt(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string prompt = Lisp.Text(args, 0, "输入整数") ?? "输入整数";
                try
                {
                    var opt = new PromptIntegerOptions("\n" + prompt + ": ");
                    var res = doc.Editor.GetInteger(opt);
                    if (res.Status != PromptStatus.OK) return Lisp.ToNil();
                    return Lisp.ToInt(res.Value);
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "整数提示失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-getint", ex);
        }
    }

        // ================= 拾取与选择集 =================

        /// <summary>(fdcl:cad-pick ["提示"]) → 让用户点选一个实体，返回句柄字符串 / nil。</summary>
        [LispFunction("fdcl:cad-pick")]
        public static ResultBuffer CadPick(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string prompt = Lisp.Text(args, 0, "选择对象") ?? "选择对象";
                try
                {
                    var opt = new PromptEntityOptions("\n" + prompt + ": ");
                    var res = doc.Editor.GetEntity(opt);
                    if (res.Status != PromptStatus.OK || res.ObjectId.IsNull) return Lisp.ToNil();
                    return Lisp.ToStr(res.ObjectId.Handle.ToString());
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "拾取实体失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-pick", ex);
        }
    }

        /// <summary>
        /// (fdcl:cad-select [模式] [类型过滤])
        /// 模式："pick"（默认，交互选择）、"all"（模型空间全部）、"pickfirst"（当前预选集）。
        /// 类型过滤如 "LINE,ARC" 或 "*TEXT"（同时认类名与 DXF 名，逗号分隔）。
        /// 返回实体句柄字符串列表；取消/无对象返回 nil。
        /// </summary>
        [LispFunction("fdcl:cad-select")]
        public static ResultBuffer CadSelect(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string mode = (Lisp.Text(args, 0, "pick") ?? "pick").Trim().ToLowerInvariant();
                string filter = Lisp.Text(args, 1, null);
                var handles = new List<string>();
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        if (mode == "all" || mode == "model" || mode == "models")
                        {
                            foreach (ObjectId id in ModelSpaceIds(tr, db))
                            {
                                if (MatchesType(TypeNameOf(tr, id), filter)) handles.Add(id.Handle.ToString());
                            }
                        }
                        else if (mode == "pickfirst" || mode == "implied" || mode == "first")
                        {
                            var res = doc.Editor.SelectImplied();
                            if (res.Status != PromptStatus.OK || res.Value == null) return Lisp.ToNil();
                            foreach (ObjectId id in res.Value.GetObjectIds())
                            {
                                if (MatchesType(TypeNameOf(tr, id), filter)) handles.Add(id.Handle.ToString());
                            }
                        }
                        else
                        {
                            var res = doc.Editor.GetSelection();
                            if (res.Status != PromptStatus.OK || res.Value == null) return Lisp.ToNil();
                            foreach (ObjectId id in res.Value.GetObjectIds())
                            {
                                if (MatchesType(TypeNameOf(tr, id), filter)) handles.Add(id.Handle.ToString());
                            }
                        }
                        tr.Commit();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "选择失败：" + ex.Message);
                    return Lisp.ToNil();
                }
                if (handles.Count == 0) return Lisp.ToNil();
                return Lisp.ToStrList(handles);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-select", ex);
        }
    }

        /// <summary>(fdcl:cad-entities ["类型过滤"]) → 模型空间实体句柄列表（"all" 的只读版，不弹交互）。</summary>
        [LispFunction("fdcl:cad-entities")]
        public static ResultBuffer CadEntities(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string filter = Lisp.Text(args, 0, null);
                try
                {
                    var handles = new List<string>();
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        foreach (ObjectId id in ModelSpaceIds(tr, db))
                        {
                            if (MatchesType(TypeNameOf(tr, id), filter)) handles.Add(id.Handle.ToString());
                        }
                        tr.Commit();
                    }
                    if (handles.Count == 0) return Lisp.ToNil();
                    return Lisp.ToStrList(handles);
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "枚举实体失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-entities", ex);
        }
    }

        // ================= 实体读取 / 修改 / 删除 =================

        /// <summary>(fdcl:cad-entity "句柄") → 关联表：类型、图层、颜色、线型、可见、范围与类型专属属性（含多段线/圆弧/点/块属性/椭圆补充项）。</summary>
        [LispFunction("fdcl:cad-entity")]
        public static ResultBuffer CadEntity(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string handle = Lisp.Text(args, 0, null);
                Database db = doc.Database;
                ObjectId id = ResolveHandle(db, handle);
                if (id.IsNull) return Lisp.ToNil();

                var pairs = new List<KeyValuePair<string, string>>();
                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var obj = tr.GetObject(id, OpenMode.ForRead);
                        var ent = obj as Entity;
                        if (ent == null) return Lisp.ToNil();

                        pairs.Add(P("handle", ent.Handle.ToString()));
                        pairs.Add(P("type", ent.GetType().Name));
                        pairs.Add(P("layer", ent.Layer));
                        try { pairs.Add(P("color", ent.Color.ColorIndex.ToString(CultureInfo.InvariantCulture))); } catch { }
                        try { pairs.Add(P("linetype", ent.Linetype)); } catch { }
                        try { pairs.Add(P("visible", ent.Visible ? "1" : "0")); } catch { }
                        try
                        {
                            var ext = ent.GeometricExtents;
                            pairs.Add(P("extents", FmtPt(ext.MinPoint) + "|" + FmtPt(ext.MaxPoint)));
                        }
                        catch { }

                        var text = obj as CadDBText;
                        if (text != null)
                        {
                            pairs.Add(P("text", text.TextString ?? string.Empty));
                            try { pairs.Add(P("height", Fmt(text.Height))); } catch { }
                            try { pairs.Add(P("position", FmtPt(text.Position))); } catch { }
                            try { pairs.Add(P("rotation", Fmt(text.Rotation * Rad2Deg))); } catch { }
                        }
                        else
                        {
                            var mtext = obj as CadMText;
                            if (mtext != null)
                            {
                                try { pairs.Add(P("text", mtext.Text ?? mtext.Contents ?? string.Empty)); } catch { }
                                try { pairs.Add(P("position", FmtPt(mtext.Location))); } catch { }
                                try { pairs.Add(P("height", Fmt(mtext.TextHeight))); } catch { }
                                try { pairs.Add(P("width", Fmt(mtext.Width))); } catch { }
                            }
                        }

                        var attrib = obj as CadAttributeReference;
                        if (attrib != null)
                        {
                            try { pairs.Add(P("tag", attrib.Tag ?? string.Empty)); } catch { }
                            try { pairs.Add(P("text", attrib.TextString ?? string.Empty)); } catch { }
                            try { pairs.Add(P("position", FmtPt(attrib.Position))); } catch { }
                            try { pairs.Add(P("height", Fmt(attrib.Height))); } catch { }
                        }

                        var br = obj as CadBlockReference;
                        if (br != null)
                        {
                            try { pairs.Add(P("name", br.Name ?? string.Empty)); } catch { }
                            try { pairs.Add(P("position", FmtPt(br.Position))); } catch { }
                            try { pairs.Add(P("rotation", Fmt(br.Rotation * Rad2Deg))); } catch { }
                            try { pairs.Add(P("scale", Fmt(br.ScaleFactors.X))); } catch { }
                        }

                        var line = obj as CadLine;
                        if (line != null)
                        {
                            pairs.Add(P("start", FmtPt(line.StartPoint)));
                            pairs.Add(P("end", FmtPt(line.EndPoint)));
                            try { pairs.Add(P("length", Fmt(line.Length))); } catch { }
                        }

                        var circle = obj as CadCircle;
                        if (circle != null)
                        {
                            pairs.Add(P("center", FmtPt(circle.Center)));
                            pairs.Add(P("radius", Fmt(circle.Radius)));
                        }

                        var poly = obj as CadPolyline;
                        if (poly != null)
                        {
                            try { pairs.Add(P("closed", poly.Closed ? "1" : "0")); } catch { }
                            try { pairs.Add(P("vertices", poly.NumberOfVertices.ToString(CultureInfo.InvariantCulture))); } catch { }
                            try { pairs.Add(P("length", Fmt(poly.Length))); } catch { }
                        }

                        var arc = obj as CadArc;
                        if (arc != null)
                        {
                            try { pairs.Add(P("center", FmtPt(arc.Center))); } catch { }
                            try { pairs.Add(P("radius", Fmt(arc.Radius))); } catch { }
                            try { pairs.Add(P("startangle", Fmt(arc.StartAngle * Rad2Deg))); } catch { }
                            try { pairs.Add(P("endangle", Fmt(arc.EndAngle * Rad2Deg))); } catch { }
                            try { pairs.Add(P("length", Fmt(arc.TotalAngle * arc.Radius))); } catch { }
                        }

                        var dbPoint = obj as CadDBPoint;
                        if (dbPoint != null)
                        {
                            try { pairs.Add(P("position", FmtPt(dbPoint.Position))); } catch { }
                        }

                        var ellipse = obj as CadEllipse;
                        if (ellipse != null)
                        {
                            try { pairs.Add(P("center", FmtPt(ellipse.Center))); } catch { }
                            try { pairs.Add(P("ratio", Fmt(ellipse.RadiusRatio))); } catch { }
                            try { pairs.Add(P("majorradius", Fmt(ellipse.MajorAxis.Length))); } catch { }
                        }

                        var curve = obj as CadCurve;
                        if (curve != null && line == null && circle == null)
                        {
                            try { pairs.Add(P("length", Fmt(curve.GetDistanceAtParameter(curve.EndParam)))); } catch { }
                        }
                        tr.Commit();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "读取实体失败：" + ex.Message);
                    return Lisp.ToNil();
                }
                return Lisp.ToPairList(pairs);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-entity", ex);
        }
    }

        /// <summary>
        /// (fdcl:cad-entity-set "句柄" "属性" "值") → T / nil
        /// 支持属性：layer、color（ACI 数字或 ByLayer/ByBlock）、linetype、visible、
        /// text（DBText/MText）、position（"x,y[,z]"）、height、rotation（度）、radius（圆/圆弧）、
        /// start / end（直线端点）、scale（块参照等比缩放）、closed（多段线闭合）、
        /// width（MText 宽度）、startangle / endangle（圆弧起止角，度）。
        /// </summary>
        [LispFunction("fdcl:cad-entity-set")]
        public static ResultBuffer CadEntitySet(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string handle = Lisp.Text(args, 0, null);
                string prop = (Lisp.Text(args, 1, null) ?? string.Empty).Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(handle) || prop.Length == 0 || Lisp.IsNil(args, 2)) return Lisp.ToNil();
                string value = Lisp.Text(args, 2, string.Empty) ?? string.Empty;

                Database db = doc.Database;
                ObjectId id = ResolveHandle(db, handle);
                if (id.IsNull) return Lisp.ToNil();

                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var ent = tr.GetObject(id, OpenMode.ForWrite) as Entity;
                        if (ent == null) return Lisp.ToNil();
                        bool ok = false;

                        switch (prop)
                        {
                            case "layer":
                                ent.Layer = value;
                                ok = true;
                                break;
                            case "color":
                            {
                                short idx;
                                if (TryParseColor(value, out idx) && idx <= 255)
                                {
                                    ent.ColorIndex = idx;
                                    ok = true;
                                }
                                break;
                            }
                            case "linetype":
                                ent.Linetype = value;
                                ok = true;
                                break;
                            case "visible":
                                ent.Visible = IsTruthy(value);
                                ok = true;
                                break;
                            case "text":
                            {
                                var text = ent as CadDBText;
                                if (text != null) { text.TextString = value; ok = true; }
                                else
                                {
                                    var mtext = ent as CadMText;
                                    if (mtext != null) { mtext.Contents = value; ok = true; }
                                }
                                break;
                            }
                            case "position":
                            {
                                double x, y, z;
                                if (!ParsePoint(value, out x, out y, out z)) return Lisp.ToNil();
                                var pt = new CadPoint3d(x, y, z);
                                var text = ent as CadDBText;
                                if (text != null) { text.Position = pt; ok = true; }
                                else
                                {
                                    var mtext = ent as CadMText;
                                    if (mtext != null) { mtext.Location = pt; ok = true; }
                                    else
                                    {
                                        var br = ent as CadBlockReference;
                                        if (br != null) { br.Position = pt; ok = true; }
                                        else
                                        {
                                            var circle = ent as CadCircle;
                                            if (circle != null) { circle.Center = pt; ok = true; }
                                            else
                                            {
                                                var arc = ent as CadArc;
                                                if (arc != null) { arc.Center = pt; ok = true; }
                                                else
                                                {
                                                    var dbPoint = ent as CadDBPoint;
                                                    if (dbPoint != null) { dbPoint.Position = pt; ok = true; }
                                                }
                                            }
                                        }
                                    }
                                }
                                break;
                            }
                            case "height":
                            {
                                double h;
                                if (!TryParseDouble(value, out h) || h <= 0) return Lisp.ToNil();
                                var text = ent as CadDBText;
                                if (text != null) { text.Height = h; ok = true; }
                                break;
                            }
                            case "rotation":
                            {
                                double deg;
                                if (!TryParseDouble(value, out deg)) return Lisp.ToNil();
                                double rad = deg * Deg2Rad;
                                var text = ent as CadDBText;
                                if (text != null) { text.Rotation = rad; ok = true; }
                                else
                                {
                                    var br = ent as CadBlockReference;
                                    if (br != null) { br.Rotation = rad; ok = true; }
                                }
                                break;
                            }
                            case "radius":
                            {
                                double r;
                                if (!TryParseDouble(value, out r) || r <= 0) return Lisp.ToNil();
                                var circle = ent as CadCircle;
                                if (circle != null) { circle.Radius = r; ok = true; }
                                else
                                {
                                    var arc = ent as CadArc;
                                    if (arc != null) { arc.Radius = r; ok = true; }
                                }
                                break;
                            }
                            case "closed":
                            {
                                var poly = ent as CadPolyline;
                                if (poly != null) { poly.Closed = IsTruthy(value); ok = true; }
                                break;
                            }
                            case "width":
                            {
                                double w;
                                if (!TryParseDouble(value, out w) || w < 0) return Lisp.ToNil();
                                var mtext = ent as CadMText;
                                if (mtext != null) { mtext.Width = w; ok = true; }
                                break;
                            }
                            case "startangle":
                            case "endangle":
                            {
                                double deg;
                                if (!TryParseDouble(value, out deg)) return Lisp.ToNil();
                                var arc = ent as CadArc;
                                if (arc != null)
                                {
                                    if (prop == "startangle") arc.StartAngle = deg * Deg2Rad;
                                    else arc.EndAngle = deg * Deg2Rad;
                                    ok = true;
                                }
                                break;
                            }
                            case "start":
                            {
                                double x, y, z;
                                if (!ParsePoint(value, out x, out y, out z)) return Lisp.ToNil();
                                var line = ent as CadLine;
                                if (line != null) { line.StartPoint = new CadPoint3d(x, y, z); ok = true; }
                                break;
                            }
                            case "end":
                            {
                                double x, y, z;
                                if (!ParsePoint(value, out x, out y, out z)) return Lisp.ToNil();
                                var line = ent as CadLine;
                                if (line != null) { line.EndPoint = new CadPoint3d(x, y, z); ok = true; }
                                break;
                            }
                            case "scale":
                            {
                                double s;
                                if (!TryParseDouble(value, out s) || s <= 0) return Lisp.ToNil();
                                var br = ent as CadBlockReference;
                                if (br != null) { br.ScaleFactors = new CadScale3d(s, s, s); ok = true; }
                                break;
                            }
                        }

                        if (!ok) return Lisp.ToNil();
                        tr.Commit();
                        return Lisp.ToT();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "修改实体失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-entity-set", ex);
        }
    }

        /// <summary>(fdcl:cad-entity-delete "句柄" | '("h1" "h2")) → 删除成功个数。</summary>
        [LispFunction("fdcl:cad-entity-delete")]
        public static ResultBuffer CadEntityDelete(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string[] handles = Lisp.StringList(args, 0);
                if (handles == null || handles.Length == 0) return Lisp.ToNil();
                Database db = doc.Database;
                int removed = 0;
                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        foreach (string handle in handles)
                        {
                            ObjectId id = ResolveHandle(db, handle);
                            if (id.IsNull) continue;
                            try
                            {
                                var ent = tr.GetObject(id, OpenMode.ForWrite) as Entity;
                                if (ent == null) continue;
                                ent.Erase();
                                removed++;
                            }
                            catch { }
                        }
                        tr.Commit();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "删除实体失败：" + ex.Message);
                    return Lisp.ToNil();
                }
                return removed > 0 ? Lisp.ToInt(removed) : Lisp.ToNil();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-entity-delete", ex);
        }
    }

        // ================= 创建基本图元 / 插入块 =================

        private static ResultBuffer AppendToModelSpace(Document doc, Func<CadBlockTableRecord, Transaction, Entity> create)
        {
            Database db = doc.Database;
            try
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var ms = (CadBlockTableRecord)tr.GetObject(bt[CadBlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    Entity ent = create(ms, tr);
                    if (ent == null) return Lisp.ToNil();
                    ObjectId id = ms.AppendEntity(ent);
                    tr.AddNewlyCreatedDBObject(ent, true);
                    tr.Commit();
                    return Lisp.ToStr(id.Handle.ToString());
                }
            }
            catch (Exception ex)
            {
                Lisp.Write(Tag + "创建图元失败：" + ex.Message);
                return Lisp.ToNil();
            }
        }

        /// <summary>(fdcl:cad-add-line x1 y1 x2 y2) → 新直线句柄。</summary>
        [LispFunction("fdcl:cad-add-line")]
        public static ResultBuffer CadAddLine(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                double x1, y1, x2, y2;
                if (!Lisp.TryReal(args, 0, out x1) || !Lisp.TryReal(args, 1, out y1)
                    || !Lisp.TryReal(args, 2, out x2) || !Lisp.TryReal(args, 3, out y2))
                    return Lisp.ToNil();
                return AppendToModelSpace(doc, (ms, tr) =>
                    new CadLine(new CadPoint3d(x1, y1, 0), new CadPoint3d(x2, y2, 0)));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-add-line", ex);
        }
    }

        /// <summary>(fdcl:cad-add-circle cx cy r) → 新圆句柄。</summary>
        [LispFunction("fdcl:cad-add-circle")]
        public static ResultBuffer CadAddCircle(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                double cx, cy, r;
                if (!Lisp.TryReal(args, 0, out cx) || !Lisp.TryReal(args, 1, out cy)
                    || !Lisp.TryReal(args, 2, out r) || r <= 0)
                    return Lisp.ToNil();
                return AppendToModelSpace(doc, (ms, tr) =>
                {
                    var circle = new CadCircle();
                    circle.Center = new CadPoint3d(cx, cy, 0);
                    circle.Radius = r;
                    return circle;
                });
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-add-circle", ex);
        }
    }

        /// <summary>(fdcl:cad-add-text x y "内容" [字高] [图层]) → 新单行文字句柄。</summary>
        [LispFunction("fdcl:cad-add-text")]
        public static ResultBuffer CadAddText(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                double x, y;
                if (!Lisp.TryReal(args, 0, out x) || !Lisp.TryReal(args, 1, out y)) return Lisp.ToNil();
                string content = Lisp.Text(args, 2, null);
                if (content == null) return Lisp.ToNil();
                double height = Lisp.Real(args, 3, 2.5);
                if (height <= 0) height = 2.5;
                string layer = Lisp.Text(args, 4, null);
                return AppendToModelSpace(doc, (ms, tr) =>
                {
                    var text = new CadDBText();
                    text.Position = new CadPoint3d(x, y, 0);
                    text.Height = height;
                    text.TextString = content;
                    if (!string.IsNullOrEmpty(layer)) text.Layer = layer;
                    return text;
                });
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-add-text", ex);
        }
    }

        /// <summary>(fdcl:cad-insert "块名" x y [缩放] [旋转角度]) → 新块参照句柄。</summary>
        [LispFunction("fdcl:cad-insert")]
        public static ResultBuffer CadInsert(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string blockName = Lisp.Text(args, 0, null);
                if (string.IsNullOrEmpty(blockName)) return Lisp.ToNil();
                double x, y;
                if (!Lisp.TryReal(args, 1, out x) || !Lisp.TryReal(args, 2, out y)) return Lisp.ToNil();
                double scale = Lisp.Real(args, 3, 1.0);
                if (scale <= 0) scale = 1.0;
                double rotation = Lisp.Real(args, 4, 0.0);
                Database db = doc.Database;
                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        if (!bt.Has(blockName))
                        {
                            Lisp.Write(Tag + "找不到块定义：" + blockName);
                            return Lisp.ToNil();
                        }
                        var br = new CadBlockReference(new CadPoint3d(x, y, 0), bt[blockName]);
                        if (Math.Abs(scale - 1.0) > 1e-9) br.ScaleFactors = new CadScale3d(scale, scale, scale);
                        if (Math.Abs(rotation) > 1e-9) br.Rotation = rotation * Deg2Rad;
                        var ms = (CadBlockTableRecord)tr.GetObject(bt[CadBlockTableRecord.ModelSpace], OpenMode.ForWrite);
                        ObjectId id = ms.AppendEntity(br);
                        tr.AddNewlyCreatedDBObject(br, true);
                        tr.Commit();
                        return Lisp.ToStr(id.Handle.ToString());
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "插入块失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-insert", ex);
        }
    }

        // ================= 图层管理 =================

        /// <summary>(fdcl:cad-layers) → 列表：每项 (名称 "1/0"启用 "1/0"冻结 "1/0"锁定 颜色号 线型名)。</summary>
        [LispFunction("fdcl:cad-layers")]
        public static ResultBuffer CadLayers(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                var rows = new List<object>();
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var lt = (CadLayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                        foreach (ObjectId id in lt)
                        {
                            var ltr = tr.GetObject(id, OpenMode.ForRead) as CadLayerTableRecord;
                            if (ltr == null) continue;
                            string linetype = string.Empty;
                            try
                            {
                                var record = tr.GetObject(ltr.LinetypeObjectId, OpenMode.ForRead) as CadLinetypeTableRecord;
                                if (record != null) linetype = record.Name;
                            }
                            catch { }
                            short colorIdx = 7;
                            try { colorIdx = ltr.Color.ColorIndex; } catch { }
                            rows.Add(new object[]
                            {
                                ltr.Name ?? string.Empty,
                                ltr.IsOff ? "0" : "1",
                                ltr.IsFrozen ? "1" : "0",
                                ltr.IsLocked ? "1" : "0",
                                colorIdx.ToString(CultureInfo.InvariantCulture),
                                linetype
                            });
                        }
                        tr.Commit();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "读取图层失败：" + ex.Message);
                    return Lisp.ToNil();
                }
                return rows.Count > 0 ? Lisp.ToNestedList(rows) : Lisp.ToNil();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-layers", ex);
        }
    }

        private static CadLayerTableRecord OpenLayer(Transaction tr, Database db, string name, OpenMode mode, out CadLayerTable table)
        {
            table = (CadLayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (string.IsNullOrEmpty(name) || !table.Has(name)) return null;
            return tr.GetObject(table[name], mode) as CadLayerTableRecord;
        }

        /// <summary>(fdcl:cad-layer-info "图层名") → 关联表。</summary>
        [LispFunction("fdcl:cad-layer-info")]
        public static ResultBuffer CadLayerInfo(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string name = Lisp.Text(args, 0, null);
                if (string.IsNullOrEmpty(name)) return Lisp.ToNil();
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        CadLayerTable table;
                        var ltr = OpenLayer(tr, db, name.Trim(), OpenMode.ForRead, out table);
                        if (ltr == null) return Lisp.ToNil();

                        var pairs = new List<KeyValuePair<string, string>>();
                        pairs.Add(P("name", ltr.Name ?? string.Empty));
                        pairs.Add(P("on", ltr.IsOff ? "0" : "1"));
                        pairs.Add(P("off", ltr.IsOff ? "1" : "0"));
                        pairs.Add(P("frozen", ltr.IsFrozen ? "1" : "0"));
                        pairs.Add(P("locked", ltr.IsLocked ? "1" : "0"));
                        try { pairs.Add(P("color", ltr.Color.ColorIndex.ToString(CultureInfo.InvariantCulture))); } catch { }
                        try { pairs.Add(P("plottable", ltr.IsPlottable ? "1" : "0")); } catch { }
                        try
                        {
                            var ltRec = tr.GetObject(ltr.LinetypeObjectId, OpenMode.ForRead) as CadLinetypeTableRecord;
                            pairs.Add(P("linetype", ltRec != null ? (ltRec.Name ?? string.Empty) : string.Empty));
                        }
                        catch { }
                        tr.Commit();
                        return Lisp.ToPairList(pairs);
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "读取图层信息失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-layer-info", ex);
        }
    }

        /// <summary>(fdcl:cad-layer-create "名称" [颜色号=7] [线型="Continuous"]) → T / nil。</summary>
        [LispFunction("fdcl:cad-layer-create")]
        public static ResultBuffer CadLayerCreate(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string name = (Lisp.Text(args, 0, null) ?? string.Empty).Trim();
                if (name.Length == 0) return Lisp.ToNil();
                int colorIdx = Lisp.Int(args, 1, 7);
                if (colorIdx < 1 || colorIdx > 255) colorIdx = 7;
                string linetype = Lisp.Text(args, 2, null);

                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var lt = (CadLayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForWrite);
                        if (lt.Has(name)) return Lisp.ToT();
                        var ltr = new CadLayerTableRecord();
                        ltr.Name = name;
                        ltr.Color = CadColor.FromColorIndex(CadColorMethod.ByAci, (short)colorIdx);
                        if (!string.IsNullOrEmpty(linetype))
                        {
                            var ltt = (CadLinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
                            if (ltt.Has(linetype)) ltr.LinetypeObjectId = ltt[linetype];
                        }
                        lt.Add(ltr);
                        tr.AddNewlyCreatedDBObject(ltr, true);
                        tr.Commit();
                        return Lisp.ToT();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "创建图层失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-layer-create", ex);
        }
    }

        /// <summary>(fdcl:cad-layer-current "图层名") → 设为当前图层，返回 T / nil。</summary>
        [LispFunction("fdcl:cad-layer-current")]
        public static ResultBuffer CadLayerCurrent(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string name = (Lisp.Text(args, 0, null) ?? string.Empty).Trim();
                if (name.Length == 0) return Lisp.ToNil();
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var lt = (CadLayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                        if (!lt.Has(name)) return Lisp.ToNil();
                        db.Clayer = lt[name];
                        tr.Commit();
                        return Lisp.ToT();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "切换当前图层失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-layer-current", ex);
        }
    }

        /// <summary>
        /// (fdcl:cad-layer-set "图层名" "属性" "值") → T / nil
        /// 属性：on / off、frozen、locked、color（ACI 1–255）、linetype、plottable。
        /// </summary>
        [LispFunction("fdcl:cad-layer-set")]
        public static ResultBuffer CadLayerSet(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string name = (Lisp.Text(args, 0, null) ?? string.Empty).Trim();
                string prop = (Lisp.Text(args, 1, null) ?? string.Empty).Trim().ToLowerInvariant();
                if (name.Length == 0 || prop.Length == 0 || Lisp.IsNil(args, 2)) return Lisp.ToNil();
                string value = Lisp.Text(args, 2, string.Empty) ?? string.Empty;
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        CadLayerTable table;
                        var ltr = OpenLayer(tr, db, name, OpenMode.ForWrite, out table);
                        if (ltr == null) return Lisp.ToNil();
                        bool ok = false;
                        switch (prop)
                        {
                            case "on":
                                ltr.IsOff = !IsTruthy(value);
                                ok = true;
                                break;
                            case "off":
                                ltr.IsOff = IsTruthy(value);
                                ok = true;
                                break;
                            case "frozen":
                                ltr.IsFrozen = IsTruthy(value);
                                ok = true;
                                break;
                            case "locked":
                                ltr.IsLocked = IsTruthy(value);
                                ok = true;
                                break;
                            case "color":
                            {
                                short idx;
                                if (TryParseColor(value, out idx) && idx >= 1 && idx <= 255)
                                {
                                    ltr.Color = CadColor.FromColorIndex(CadColorMethod.ByAci, idx);
                                    ok = true;
                                }
                                break;
                            }
                            case "linetype":
                            {
                                var ltt = (CadLinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
                                if (ltt.Has(value))
                                {
                                    ltr.LinetypeObjectId = ltt[value];
                                    ok = true;
                                }
                                break;
                            }
                            case "plottable":
                            case "plot":
                                ltr.IsPlottable = IsTruthy(value);
                                ok = true;
                                break;
                        }
                        if (!ok) return Lisp.ToNil();
                        tr.Commit();
                        return Lisp.ToT();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "修改图层失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-layer-set", ex);
        }
    }

        /// <summary>(fdcl:cad-layer-delete "图层名") → 删除空图层，返回 T / nil。</summary>
        [LispFunction("fdcl:cad-layer-delete")]
        public static ResultBuffer CadLayerDelete(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string name = (Lisp.Text(args, 0, null) ?? string.Empty).Trim();
                if (name.Length == 0 || string.Equals(name, "0", StringComparison.OrdinalIgnoreCase)) return Lisp.ToNil();
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        CadLayerTable table;
                        var ltr = OpenLayer(tr, db, name, OpenMode.ForWrite, out table);
                        if (ltr == null) return Lisp.ToNil();
                        ltr.Erase();
                        tr.Commit();
                        return Lisp.ToT();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "删除图层失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-layer-delete", ex);
        }
    }

        /// <summary>
        /// 图层状态动作号：0=on 1=off 2=freeze 3=thaw 4=lock 5=unlock，无法识别返回 -1。
        /// 单独抽出来供参数校验与自检复用。
        /// </summary>
        public static int LayerStateAction(string state)
        {
            switch ((state ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "on": case "enable": case "1": return 0;
                case "off": case "disable": case "0": return 1;
                case "freeze": case "frozen": return 2;
                case "thaw": case "unfreeze": return 3;
                case "lock": case "locked": return 4;
                case "unlock": return 5;
                default: return -1;
            }
        }

        /// <summary>把 ModelExtents 的 "minx,miny,maxx,maxy" 解析成 4 个 double；格式不对返回 null。</summary>
        public static List<double> ParseExtents(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string[] parts = text.Split(',');
            if (parts.Length != 4) return null;
            var values = new List<double>();
            foreach (string p in parts)
            {
                double d;
                if (!double.TryParse(p.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return null;
                values.Add(d);
            }
            return values;
        }

        /// <summary>
        /// (fdcl:cad-layer-state "图层名或通配模式" "on|off|freeze|thaw|lock|unlock") → 实际变更的图层数（整数）
        /// 批量设置图层状态：支持逗号分隔与通配（如 "WALL*,DOOR*"、"*"）；
        /// 当前图层与图层 "0" 不会被冻结，图层 "0" 不会被锁定（CAD 本身不允许）；单个失败不影响其余图层。
        /// </summary>
        [LispFunction("fdcl:cad-layer-state")]
        public static ResultBuffer CadLayerState(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string pattern = (Lisp.Text(args, 0, null) ?? string.Empty).Trim();
                string state = Lisp.Text(args, 1, null);
                int action = LayerStateAction(state);
                if (pattern.Length == 0 || action < 0) return Lisp.ToNil();
                try
                {
                    Database db = doc.Database;
                    int changed = 0;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var lt = (CadLayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                        string current = null;
                        try
                        {
                            var cur = tr.GetObject(db.Clayer, OpenMode.ForRead) as CadLayerTableRecord;
                            if (cur != null) current = cur.Name;
                        }
                        catch { }
                        var targets = new List<ObjectId>();
                        foreach (ObjectId id in lt)
                        {
                            var rec = tr.GetObject(id, OpenMode.ForRead) as CadLayerTableRecord;
                            if (rec == null) continue;
                            string layerName = rec.Name ?? string.Empty;
                            if (!MatchesList(layerName, pattern)) continue;
                            if (action == 2 && (string.Equals(layerName, current, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(layerName, "0", StringComparison.OrdinalIgnoreCase))) continue;
                            if (action == 4 && string.Equals(layerName, "0", StringComparison.OrdinalIgnoreCase)) continue;
                            targets.Add(id);
                        }
                        foreach (ObjectId id in targets)
                        {
                            try
                            {
                                var rec = tr.GetObject(id, OpenMode.ForWrite) as CadLayerTableRecord;
                                if (rec == null) continue;
                                switch (action)
                                {
                                    case 0: if (rec.IsOff) { rec.IsOff = false; changed++; } break;
                                    case 1: if (!rec.IsOff) { rec.IsOff = true; changed++; } break;
                                    case 2: if (!rec.IsFrozen) { rec.IsFrozen = true; changed++; } break;
                                    case 3: if (rec.IsFrozen) { rec.IsFrozen = false; changed++; } break;
                                    case 4: if (!rec.IsLocked) { rec.IsLocked = true; changed++; } break;
                                    case 5: if (rec.IsLocked) { rec.IsLocked = false; changed++; } break;
                                }
                            }
                            catch { }
                        }
                        tr.Commit();
                    }
                    return Lisp.ToInt(changed);
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "批量设置图层状态失败：" + ex.Message);
                    return Lisp.ToNil();
                }

        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-layer-state", ex);
        }
    }

        /// <summary>(fdcl:cad-extents) → (minx miny maxx maxy)；模型空间没有可量取实体时返回 nil。</summary>
        [LispFunction("fdcl:cad-extents")]
        public static ResultBuffer CadExtents(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                try
                {
                    List<double> values = ParseExtents(ModelExtents(doc.Database));
                    if (values == null) return Lisp.ToNil();
                    var boxed = new List<object>(values.Count);
                    foreach (double d in values) boxed.Add(d);
                    return Lisp.ToNestedList(boxed);
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "读取图形范围失败：" + ex.Message);
                    return Lisp.ToNil();
                }

        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-extents", ex);
        }
    }

        /// <summary>(fdcl:cad-blocks) → 块定义名列表。</summary>
        [LispFunction("fdcl:cad-blocks")]
        public static ResultBuffer CadBlocks(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                var names = new List<string>();
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        foreach (ObjectId id in bt)
                        {
                            var rec = tr.GetObject(id, OpenMode.ForRead) as CadBlockTableRecord;
                            if (rec != null && !string.IsNullOrEmpty(rec.Name)) names.Add(rec.Name);
                        }
                        tr.Commit();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "读取块表失败：" + ex.Message);
                    return Lisp.ToNil();
                }
                return names.Count > 0 ? Lisp.ToStrList(names) : Lisp.ToNil();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-blocks", ex);
        }
    }

        // ================= 条件查询 / 框选 / 多边形选择 =================

        /// <summary>
        /// (fdcl:cad-find ["type=LINE,*TEXT"] ["layer=0,WALLS*"] ["text=*abc*"] ["color=1"]
        ///                ["space=model|paper|all"] ["limit=50"]) → 句柄列表 / nil
        /// 各条件之间是「与」关系；类型/图层/文字支持逗号分隔的通配模式。
        /// </summary>
        [LispFunction("fdcl:cad-find")]
        public static ResultBuffer CadFind(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string typeFilter = null, layerFilter = null, textFilter = null, colorFilter = null;
                string space = "model";
                int limit = 0;
                TypedValue[] arr = Lisp.Arr(args);
                for (int i = 0; i < arr.Length; i++)
                {
                    string raw = Lisp.Text(args, i, null);
                    string key, value;
                    if (!TryParseKeyValue(raw, out key, out value))
                    {
                        Lisp.Write(Tag + "查询条件应为 key=value 形式：" + (raw ?? "nil"));
                        return Lisp.ToNil();
                    }
                    switch (key)
                    {
                        case "type": typeFilter = value; break;
                        case "layer": layerFilter = value; break;
                        case "text": textFilter = value; break;
                        case "color": colorFilter = value; break;
                        case "space":
                            space = value.ToLowerInvariant();
                            if (space != "model" && space != "paper" && space != "all")
                            {
                                Lisp.Write(Tag + "查询 space 只能是 model / paper / all");
                                return Lisp.ToNil();
                            }
                            break;
                        case "limit":
                        {
                            int parsed;
                            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) || parsed <= 0)
                            {
                                Lisp.Write(Tag + "查询 limit 应为正整数");
                                return Lisp.ToNil();
                            }
                            limit = parsed;
                            break;
                        }
                        default:
                            Lisp.Write(Tag + "未知查询条件：" + key);
                            return Lisp.ToNil();
                    }
                }
                short colorIndex = -1;
                if (!string.IsNullOrEmpty(colorFilter) && !TryParseColor(colorFilter, out colorIndex))
                {
                    Lisp.Write(Tag + "查询 color 无效：" + colorFilter);
                    return Lisp.ToNil();
                }

                var handles = new List<string>();
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var ids = new List<ObjectId>();
                        CollectSpaceIds(tr, db, space, ids);
                        foreach (ObjectId id in ids)
                        {
                            if (limit > 0 && handles.Count >= limit) break;
                            CadDBObject obj;
                            try { obj = tr.GetObject(id, OpenMode.ForRead); }
                            catch { continue; }
                            if (obj == null) continue;
                            if (!string.IsNullOrEmpty(typeFilter) && !MatchesType(obj.GetType().Name, typeFilter)) continue;
                            var ent = obj as Entity;
                            if (ent == null) continue;
                            if (!string.IsNullOrEmpty(layerFilter) && !MatchesList(ent.Layer, layerFilter)) continue;
                            if (!string.IsNullOrEmpty(textFilter))
                            {
                                string text = EntityText(obj);
                                if (text == null || !MatchesList(text, textFilter)) continue;
                            }
                            if (colorIndex >= 0)
                            {
                                int ci = -1;
                                try { ci = ent.ColorIndex; } catch { }
                                if (ci != colorIndex) continue;
                            }
                            handles.Add(id.Handle.ToString());
                        }
                        tr.Commit();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "条件查询失败：" + ex.Message);
                    return Lisp.ToNil();
                }
                return handles.Count > 0 ? Lisp.ToStrList(handles) : Lisp.ToNil();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-find", ex);
        }
    }

        private static CadSelectionFilter MakeStartFilter(string typeFilter)
        {
            if (string.IsNullOrEmpty(typeFilter) || typeFilter.Trim().Length == 0 || typeFilter.Trim() == "*") return null;
            return new CadSelectionFilter(new[] { new TypedValue((int)CadDxfCode.Start, typeFilter) });
        }

        /// <summary>
        /// (fdcl:cad-select-window x1 y1 x2 y2 ["window"|"crossing"] [类型过滤]) → 句柄列表 / nil
        /// 窗口选择（完全在框内）或窗交选择（穿过框也算）。
        /// </summary>
        [LispFunction("fdcl:cad-select-window")]
        public static ResultBuffer CadSelectWindow(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                double x1, y1, x2, y2;
                if (!Lisp.TryReal(args, 0, out x1) || !Lisp.TryReal(args, 1, out y1)
                    || !Lisp.TryReal(args, 2, out x2) || !Lisp.TryReal(args, 3, out y2))
                    return Lisp.ToNil();
                string mode = (Lisp.Text(args, 4, "window") ?? "window").Trim().ToLowerInvariant();
                string filter = Lisp.Text(args, 5, null);
                bool crossing;
                if (mode == "crossing" || mode == "c" || mode == "cross") crossing = true;
                else if (mode == "window" || mode == "w") crossing = false;
                else return Lisp.ToNil();
                try
                {
                    var p1 = new CadPoint3d(Math.Min(x1, x2), Math.Min(y1, y2), 0);
                    var p2 = new CadPoint3d(Math.Max(x1, x2), Math.Max(y1, y2), 0);
                    CadSelectionFilter sf = MakeStartFilter(filter);
                    PromptSelectionResult res = crossing
                        ? doc.Editor.SelectCrossingWindow(p1, p2, sf)
                        : doc.Editor.SelectWindow(p1, p2, sf);
                    if (res.Status != PromptStatus.OK || res.Value == null) return Lisp.ToNil();
                    var handles = new List<string>();
                    foreach (ObjectId id in res.Value.GetObjectIds()) handles.Add(id.Handle.ToString());
                    return handles.Count > 0 ? Lisp.ToStrList(handles) : Lisp.ToNil();
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "框选失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-select-window", ex);
        }
    }

        /// <summary>
        /// (fdcl:cad-select-polygon '("0,0" "100,0" "100,100" "0,100") ["window"|"crossing"] [类型过滤])
        /// → 句柄列表 / nil（至少 3 个顶点）。
        /// </summary>
        [LispFunction("fdcl:cad-select-polygon")]
        public static ResultBuffer CadSelectPolygon(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string[] pointTexts = Lisp.StringList(args, 0);
                if (pointTexts == null || pointTexts.Length < 3) return Lisp.ToNil();
                string mode = (Lisp.Text(args, 1, "window") ?? "window").Trim().ToLowerInvariant();
                string filter = Lisp.Text(args, 2, null);
                bool crossing;
                if (mode == "crossing" || mode == "c" || mode == "cross") crossing = true;
                else if (mode == "window" || mode == "w") crossing = false;
                else return Lisp.ToNil();
                var pts = new CadPoint3dCollection();
                foreach (string ptText in pointTexts)
                {
                    double x, y, z;
                    if (!ParsePoint(ptText, out x, out y, out z))
                    {
                        Lisp.Write(Tag + "多边形点格式无效：" + ptText);
                        return Lisp.ToNil();
                    }
                    pts.Add(new CadPoint3d(x, y, 0));
                }
                try
                {
                    CadSelectionFilter sf = MakeStartFilter(filter);
                    PromptSelectionResult res = crossing
                        ? doc.Editor.SelectCrossingPolygon(pts, sf)
                        : doc.Editor.SelectWindowPolygon(pts, sf);
                    if (res.Status != PromptStatus.OK || res.Value == null) return Lisp.ToNil();
                    var handles = new List<string>();
                    foreach (ObjectId id in res.Value.GetObjectIds()) handles.Add(id.Handle.ToString());
                    return handles.Count > 0 ? Lisp.ToStrList(handles) : Lisp.ToNil();
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "多边形选择失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-select-polygon", ex);
        }
    }

        // ================= 创建基本图元（扩展） =================

        /// <summary>(fdcl:cad-add-mtext x y "内容" [字高=2.5] [宽度=0] [图层]) → 新多行文字句柄。</summary>
        [LispFunction("fdcl:cad-add-mtext")]
        public static ResultBuffer CadAddMText(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                double x, y;
                if (!Lisp.TryReal(args, 0, out x) || !Lisp.TryReal(args, 1, out y)) return Lisp.ToNil();
                string content = Lisp.Text(args, 2, null);
                if (content == null) return Lisp.ToNil();
                double height = Lisp.Real(args, 3, 2.5);
                if (height <= 0) height = 2.5;
                double width = Lisp.Real(args, 4, 0);
                if (width < 0) width = 0;
                string layer = Lisp.Text(args, 5, null);
                return AppendToModelSpace(doc, (ms, tr) =>
                {
                    var mt = new CadMText();
                    mt.Location = new CadPoint3d(x, y, 0);
                    mt.TextHeight = height;
                    mt.Width = width;
                    mt.Contents = content;
                    if (!string.IsNullOrEmpty(layer)) mt.Layer = layer;
                    return mt;
                });
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-add-mtext", ex);
        }
    }

        /// <summary>
        /// (fdcl:cad-add-polyline '("0,0" "10,0" "10,10") [闭合=T/nil] [图层]) → 新多段线句柄。
        /// 点串也可用换行 / | 分隔的单个字符串。
        /// </summary>
        [LispFunction("fdcl:cad-add-polyline")]
        public static ResultBuffer CadAddPolyline(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string[] pointTexts = Lisp.StringList(args, 0);
                if (pointTexts == null || pointTexts.Length < 2) return Lisp.ToNil();
                bool closed = Lisp.Bool(args, 1, false);
                string layer = Lisp.Text(args, 2, null);
                var pts = new List<CadPoint2d>();
                foreach (string ptText in pointTexts)
                {
                    double x, y, z;
                    if (!ParsePoint(ptText, out x, out y, out z))
                    {
                        Lisp.Write(Tag + "多段线点格式无效：" + ptText);
                        return Lisp.ToNil();
                    }
                    pts.Add(new CadPoint2d(x, y));
                }
                return AppendToModelSpace(doc, (ms, tr) =>
                {
                    var pl = new CadPolyline();
                    for (int i = 0; i < pts.Count; i++) pl.AddVertexAt(i, pts[i], 0.0, 0.0, 0.0);
                    pl.Closed = closed;
                    if (!string.IsNullOrEmpty(layer)) pl.Layer = layer;
                    return pl;
                });
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-add-polyline", ex);
        }
    }

        /// <summary>(fdcl:cad-add-arc cx cy 半径 起始角 终止角 [图层]) → 新圆弧句柄（角度为度，逆时针）。</summary>
        [LispFunction("fdcl:cad-add-arc")]
        public static ResultBuffer CadAddArc(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                double cx, cy, r, startDeg, endDeg;
                if (!Lisp.TryReal(args, 0, out cx) || !Lisp.TryReal(args, 1, out cy)
                    || !Lisp.TryReal(args, 2, out r) || r <= 0
                    || !Lisp.TryReal(args, 3, out startDeg) || !Lisp.TryReal(args, 4, out endDeg))
                    return Lisp.ToNil();
                double startRad, endRad;
                if (!TryNormalizeArcAngles(startDeg, endDeg, out startRad, out endRad)) return Lisp.ToNil();
                string layer = Lisp.Text(args, 5, null);
                return AppendToModelSpace(doc, (ms, tr) =>
                {
                    var arc = new CadArc(new CadPoint3d(cx, cy, 0), r, startRad, endRad);
                    if (!string.IsNullOrEmpty(layer)) arc.Layer = layer;
                    return arc;
                });
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-add-arc", ex);
        }
    }

        /// <summary>(fdcl:cad-add-point x y [z | 图层] [图层]) → 新点对象句柄。</summary>
        [LispFunction("fdcl:cad-add-point")]
        public static ResultBuffer CadAddPoint(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                double x, y;
                if (!Lisp.TryReal(args, 0, out x) || !Lisp.TryReal(args, 1, out y)) return Lisp.ToNil();
                double z = 0;
                string layer = null;
                if (!Lisp.IsNil(args, 2))
                {
                    double parsedZ;
                    if (Lisp.TryReal(args, 2, out parsedZ)) z = parsedZ;
                    else layer = Lisp.Text(args, 2, null);
                }
                string layer3 = Lisp.Text(args, 3, null);
                if (!string.IsNullOrEmpty(layer3)) layer = layer3;
                return AppendToModelSpace(doc, (ms, tr) =>
                {
                    var pt = new CadDBPoint(new CadPoint3d(x, y, z));
                    if (!string.IsNullOrEmpty(layer)) pt.Layer = layer;
                    return pt;
                });
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-add-point", ex);
        }
    }

        /// <summary>
        /// (fdcl:cad-add-ellipse cx cy 长半轴 短长比 [旋转角度=0] [图层]) → 新椭圆句柄。
        /// 短长比 = 短半轴 / 长半轴，取值 (0, 1]；旋转角为度。
        /// </summary>
        [LispFunction("fdcl:cad-add-ellipse")]
        public static ResultBuffer CadAddEllipse(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                double cx, cy, major, ratio;
                if (!Lisp.TryReal(args, 0, out cx) || !Lisp.TryReal(args, 1, out cy)
                    || !Lisp.TryReal(args, 2, out major) || major <= 0
                    || !Lisp.TryReal(args, 3, out ratio) || ratio <= 0 || ratio > 1)
                    return Lisp.ToNil();
                double rotDeg = Lisp.Real(args, 4, 0);
                string layer = Lisp.Text(args, 5, null);
                double rot = rotDeg * Deg2Rad;
                return AppendToModelSpace(doc, (ms, tr) =>
                {
                    var majorVec = new CadVector3d(major * Math.Cos(rot), major * Math.Sin(rot), 0);
                    var el = new CadEllipse(new CadPoint3d(cx, cy, 0), new CadVector3d(0, 0, 1), majorVec, ratio, 0.0, Math.PI * 2.0);
                    if (!string.IsNullOrEmpty(layer)) el.Layer = layer;
                    return el;
                });
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-add-ellipse", ex);
        }
    }

        // ================= 几何变换 / 复制 / 分解 =================

        private static ResultBuffer TransformEntities(Document doc, string[] handles, CadMatrix3d matrix)
        {
            Database db = doc.Database;
            int done = 0;
            try
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    foreach (string handle in handles)
                    {
                        ObjectId id = ResolveHandle(db, handle);
                        if (id.IsNull) continue;
                        try
                        {
                            var ent = tr.GetObject(id, OpenMode.ForWrite) as Entity;
                            if (ent == null) continue;
                            ent.TransformBy(matrix);
                            done++;
                        }
                        catch { }
                    }
                    tr.Commit();
                }
            }
            catch (Exception ex)
            {
                Lisp.Write(Tag + "变换实体失败：" + ex.Message);
                return Lisp.ToNil();
            }
            return done > 0 ? Lisp.ToInt(done) : Lisp.ToNil();
        }

        /// <summary>(fdcl:cad-move 句柄|句柄表 dx dy [dz]) → 移动成功个数 / nil。</summary>
        [LispFunction("fdcl:cad-move")]
        public static ResultBuffer CadMove(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string[] handles = Lisp.StringList(args, 0);
                double dx, dy, dz;
                if (handles == null || handles.Length == 0
                    || !Lisp.TryReal(args, 1, out dx) || !Lisp.TryReal(args, 2, out dy))
                    return Lisp.ToNil();
                if (!Lisp.TryReal(args, 3, out dz)) dz = 0;
                CadMatrix3d m = CadMatrix3d.Displacement(new CadVector3d(dx, dy, dz));
                return TransformEntities(doc, handles, m);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-move", ex);
        }
    }

        /// <summary>(fdcl:cad-copy 句柄|句柄表 dx dy [dz]) → 新实体句柄列表 / nil。</summary>
        [LispFunction("fdcl:cad-copy")]
        public static ResultBuffer CadCopy(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string[] handles = Lisp.StringList(args, 0);
                double dx, dy, dz;
                if (handles == null || handles.Length == 0
                    || !Lisp.TryReal(args, 1, out dx) || !Lisp.TryReal(args, 2, out dy))
                    return Lisp.ToNil();
                if (!Lisp.TryReal(args, 3, out dz)) dz = 0;
                CadMatrix3d matrix = CadMatrix3d.Displacement(new CadVector3d(dx, dy, dz));
                var created = new List<string>();
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        foreach (string handle in handles)
                        {
                            ObjectId id = ResolveHandle(db, handle);
                            if (id.IsNull) continue;
                            try
                            {
                                var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                                if (ent == null) continue;
                                string nh = AppendClone(tr, ent, matrix);
                                if (nh != null) created.Add(nh);
                            }
                            catch { }
                        }
                        tr.Commit();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "复制实体失败：" + ex.Message);
                    return Lisp.ToNil();
                }
                return created.Count > 0 ? Lisp.ToStrList(created) : Lisp.ToNil();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-copy", ex);
        }
    }

        /// <summary>(fdcl:cad-rotate 句柄|句柄表 基点X 基点Y 角度) → 旋转成功个数 / nil（角度为度，逆时针）。</summary>
        [LispFunction("fdcl:cad-rotate")]
        public static ResultBuffer CadRotate(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string[] handles = Lisp.StringList(args, 0);
                double bx, by, deg;
                if (handles == null || handles.Length == 0
                    || !Lisp.TryReal(args, 1, out bx) || !Lisp.TryReal(args, 2, out by)
                    || !Lisp.TryReal(args, 3, out deg))
                    return Lisp.ToNil();
                CadMatrix3d m = CadMatrix3d.Rotation(deg * Deg2Rad, new CadVector3d(0, 0, 1), new CadPoint3d(bx, by, 0));
                return TransformEntities(doc, handles, m);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-rotate", ex);
        }
    }

        /// <summary>(fdcl:cad-scale 句柄|句柄表 基点X 基点Y 比例) → 缩放成功个数 / nil（比例 &gt; 0）。</summary>
        [LispFunction("fdcl:cad-scale")]
        public static ResultBuffer CadScale(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string[] handles = Lisp.StringList(args, 0);
                double bx, by, factor;
                if (handles == null || handles.Length == 0
                    || !Lisp.TryReal(args, 1, out bx) || !Lisp.TryReal(args, 2, out by)
                    || !Lisp.TryReal(args, 3, out factor) || factor <= 0)
                    return Lisp.ToNil();
                CadMatrix3d m = CadMatrix3d.Scaling(factor, new CadPoint3d(bx, by, 0));
                return TransformEntities(doc, handles, m);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-scale", ex);
        }
    }

        /// <summary>
        /// (fdcl:cad-mirror 句柄|句柄表 x1 y1 x2 y2 [是否删除原对象=T/nil，默认 nil])
        /// → 镜像生成的新句柄列表 / nil。
        /// </summary>
        [LispFunction("fdcl:cad-mirror")]
        public static ResultBuffer CadMirror(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string[] handles = Lisp.StringList(args, 0);
                double x1, y1, x2, y2;
                if (handles == null || handles.Length == 0
                    || !Lisp.TryReal(args, 1, out x1) || !Lisp.TryReal(args, 2, out y1)
                    || !Lisp.TryReal(args, 3, out x2) || !Lisp.TryReal(args, 4, out y2))
                    return Lisp.ToNil();
                bool eraseSource = OptionalBool(args, 5, false);
                double dx = x2 - x1, dy = y2 - y1;
                if (Math.Abs(dx) < 1e-12 && Math.Abs(dy) < 1e-12)
                {
                    Lisp.Write(Tag + "镜像轴两点不能重合");
                    return Lisp.ToNil();
                }
                CadMatrix3d matrix = CadMatrix3d.Mirroring(
                    new CadPlane(new CadPoint3d(x1, y1, 0), new CadVector3d(-dy, dx, 0)));
                var created = new List<string>();
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        foreach (string handle in handles)
                        {
                            ObjectId id = ResolveHandle(db, handle);
                            if (id.IsNull) continue;
                            try
                            {
                                var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                                if (ent == null) continue;
                                string nh = AppendClone(tr, ent, matrix);
                                if (nh == null) continue;
                                created.Add(nh);
                                if (eraseSource)
                                {
                                    ent.UpgradeOpen();
                                    ent.Erase();
                                }
                            }
                            catch { }
                        }
                        tr.Commit();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "镜像实体失败：" + ex.Message);
                    return Lisp.ToNil();
                }
                return created.Count > 0 ? Lisp.ToStrList(created) : Lisp.ToNil();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-mirror", ex);
        }
    }

        /// <summary>
        /// (fdcl:cad-explode "句柄" [是否删除原对象=T/nil，默认 T]) → 分解出的新句柄列表 / nil。
        /// 子图元追加到原实体所在的空间/块定义。
        /// </summary>
        [LispFunction("fdcl:cad-explode")]
        public static ResultBuffer CadExplode(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string handle = Lisp.Text(args, 0, null);
                if (string.IsNullOrEmpty(handle)) return Lisp.ToNil();
                bool erase = OptionalBool(args, 1, true);
                var created = new List<string>();
                try
                {
                    Database db = doc.Database;
                    ObjectId id = ResolveHandle(db, handle);
                    if (id.IsNull) return Lisp.ToNil();
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (ent == null) return Lisp.ToNil();
                        var owner = tr.GetObject(ent.OwnerId, OpenMode.ForWrite) as CadBlockTableRecord;
                        if (owner == null) return Lisp.ToNil();
                        var children = new CadDBObjectCollection();
                        ent.Explode(children);
                        foreach (CadDBObject child in children)
                        {
                            var ce = child as Entity;
                            if (ce == null)
                            {
                                try { child.Dispose(); } catch { }
                                continue;
                            }
                            try
                            {
                                ObjectId nid = owner.AppendEntity(ce);
                                tr.AddNewlyCreatedDBObject(ce, true);
                                created.Add(nid.Handle.ToString());
                            }
                            catch
                            {
                                try { ce.Dispose(); } catch { }
                            }
                        }
                        if (created.Count > 0 && erase)
                        {
                            ent.UpgradeOpen();
                            ent.Erase();
                        }
                        tr.Commit();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "分解实体失败：" + ex.Message);
                    return Lisp.ToNil();
                }
                return created.Count > 0 ? Lisp.ToStrList(created) : Lisp.ToNil();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-explode", ex);
        }
    }

        // ================= 块定义 / 块属性 =================

        /// <summary>
        /// (fdcl:cad-block-info "块名") → 关联表：name、base、entities、attribdefs、
        /// layout、anonymous、hasattribs、contents（定义内图元类型清单）。
        /// </summary>
        [LispFunction("fdcl:cad-block-info")]
        public static ResultBuffer CadBlockInfo(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string name = (Lisp.Text(args, 0, null) ?? string.Empty).Trim();
                if (name.Length == 0) return Lisp.ToNil();
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        if (!bt.Has(name)) return Lisp.ToNil();
                        var rec = tr.GetObject(bt[name], OpenMode.ForRead) as CadBlockTableRecord;
                        if (rec == null) return Lisp.ToNil();

                        int entities = 0, attribDefs = 0;
                        var types = new List<string>();
                        foreach (ObjectId id in rec)
                        {
                            CadDBObject o;
                            try { o = tr.GetObject(id, OpenMode.ForRead); }
                            catch { continue; }
                            if (o == null) continue;
                            if (o is Entity) entities++;
                            string tn = o.GetType().Name;
                            if (string.Equals(tn, "AttributeDefinition", StringComparison.OrdinalIgnoreCase)) attribDefs++;
                            if (!types.Contains(tn)) types.Add(tn);
                        }

                        var pairs = new List<KeyValuePair<string, string>>();
                        pairs.Add(P("name", rec.Name ?? string.Empty));
                        try { pairs.Add(P("base", FmtPt(rec.Origin))); } catch { }
                        pairs.Add(P("entities", entities.ToString(CultureInfo.InvariantCulture)));
                        pairs.Add(P("attribdefs", attribDefs.ToString(CultureInfo.InvariantCulture)));
                        try { pairs.Add(P("layout", rec.IsLayout ? "1" : "0")); } catch { }
                        try { pairs.Add(P("anonymous", rec.IsAnonymous ? "1" : "0")); } catch { }
                        try { pairs.Add(P("hasattribs", rec.HasAttributeDefinitions ? "1" : "0")); } catch { }
                        pairs.Add(P("contents", types.Count > 0 ? string.Join(",", types.ToArray()) : string.Empty));
                        tr.Commit();
                        return Lisp.ToPairList(pairs);
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "读取块信息失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-block-info", ex);
        }
    }

        /// <summary>(fdcl:cad-block-create "块名" [基点X=0] [基点Y=0]) → 新建空块定义，返回 T / nil。</summary>
        [LispFunction("fdcl:cad-block-create")]
        public static ResultBuffer CadBlockCreate(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string name = (Lisp.Text(args, 0, null) ?? string.Empty).Trim();
                if (name.Length == 0) return Lisp.ToNil();
                if (IsProtectedBlockName(name))
                {
                    Lisp.Write(Tag + "块名不能以 * 开头（布局/匿名块保留）：" + name);
                    return Lisp.ToNil();
                }
                double bx, by;
                if (!Lisp.TryReal(args, 1, out bx)) bx = 0;
                if (!Lisp.TryReal(args, 2, out by)) by = 0;
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
                        if (bt.Has(name)) return Lisp.ToT();
                        var rec = new CadBlockTableRecord();
                        rec.Name = name;
                        rec.Origin = new CadPoint3d(bx, by, 0);
                        bt.Add(rec);
                        tr.AddNewlyCreatedDBObject(rec, true);
                        tr.Commit();
                        return Lisp.ToT();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "创建块失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-block-create", ex);
        }
    }

        /// <summary>(fdcl:cad-block-delete "块名") → 删除未被引用的块定义，返回 T / nil。</summary>
        [LispFunction("fdcl:cad-block-delete")]
        public static ResultBuffer CadBlockDelete(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string name = (Lisp.Text(args, 0, null) ?? string.Empty).Trim();
                if (name.Length == 0 || IsProtectedBlockName(name)) return Lisp.ToNil();
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        if (!bt.Has(name)) return Lisp.ToNil();
                        var rec = tr.GetObject(bt[name], OpenMode.ForRead) as CadBlockTableRecord;
                        if (rec == null) return Lisp.ToNil();
                        if (rec.IsLayout)
                        {
                            Lisp.Write(Tag + "布局块不能删除：" + name);
                            return Lisp.ToNil();
                        }
                        rec.UpgradeOpen();
                        rec.Erase();
                        tr.Commit();
                        return Lisp.ToT();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "删除块失败（块可能仍被参照）：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-block-delete", ex);
        }
    }

        /// <summary>(fdcl:cad-attribs 块参照句柄) → 关联表 (("TAG" "值") ...) / nil。</summary>
        [LispFunction("fdcl:cad-attribs")]
        public static ResultBuffer CadAttribs(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string handle = Lisp.Text(args, 0, null);
                if (string.IsNullOrEmpty(handle)) return Lisp.ToNil();
                try
                {
                    Database db = doc.Database;
                    ObjectId id = ResolveHandle(db, handle);
                    if (id.IsNull) return Lisp.ToNil();
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var br = tr.GetObject(id, OpenMode.ForRead) as CadBlockReference;
                        if (br == null) return Lisp.ToNil();
                        var pairs = new List<KeyValuePair<string, string>>();
                        foreach (ObjectId aid in br.AttributeCollection)
                        {
                            var att = tr.GetObject(aid, OpenMode.ForRead) as CadAttributeReference;
                            if (att != null) pairs.Add(P(att.Tag ?? string.Empty, att.TextString ?? string.Empty));
                        }
                        tr.Commit();
                        return pairs.Count > 0 ? Lisp.ToPairList(pairs) : Lisp.ToNil();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "读取块属性失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-attribs", ex);
        }
    }

        /// <summary>(fdcl:cad-attrib-set 块参照句柄 "TAG" "新值") → 修改块属性文字，返回 T / nil。</summary>
        [LispFunction("fdcl:cad-attrib-set")]
        public static ResultBuffer CadAttribSet(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string handle = Lisp.Text(args, 0, null);
                string tag = (Lisp.Text(args, 1, null) ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(handle) || tag.Length == 0 || Lisp.IsNil(args, 2)) return Lisp.ToNil();
                string value = Lisp.Text(args, 2, string.Empty) ?? string.Empty;
                try
                {
                    Database db = doc.Database;
                    ObjectId id = ResolveHandle(db, handle);
                    if (id.IsNull) return Lisp.ToNil();
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var br = tr.GetObject(id, OpenMode.ForWrite) as CadBlockReference;
                        if (br == null) return Lisp.ToNil();
                        foreach (ObjectId aid in br.AttributeCollection)
                        {
                            var att = tr.GetObject(aid, OpenMode.ForWrite) as CadAttributeReference;
                            if (att == null) continue;
                            if (!string.Equals((att.Tag ?? string.Empty).Trim(), tag, StringComparison.OrdinalIgnoreCase)) continue;
                            att.TextString = value;
                            tr.Commit();
                            return Lisp.ToT();
                        }
                        return Lisp.ToNil();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "修改块属性失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-attrib-set", ex);
        }
    }

        // ================= 扩展数据（XData） =================

        /// <summary>
        /// (fdcl:cad-xdata-set 句柄 "APPNAME" 值1 值2 ...) → T / nil
        /// 字符串→1000、整数→1070/1071、实数→1040、T/nil→1071、2~3 数字的表→1010 点；
        /// 应用名不存在时自动注册 RegApp。
        /// </summary>
        [LispFunction("fdcl:cad-xdata-set")]
        public static ResultBuffer CadXDataSet(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string handle = Lisp.Text(args, 0, null);
                string app = (Lisp.Text(args, 1, null) ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(handle) || app.Length == 0) return Lisp.ToNil();
                TypedValue[] arr = Lisp.Arr(args);
                if (arr.Length <= 2)
                {
                    Lisp.Write(Tag + "xdata-set 至少需要一个值");
                    return Lisp.ToNil();
                }

                var values = new List<TypedValue> { new TypedValue(1001, app) };
                for (int i = 2; i < arr.Length; i++)
                {
                    TypedValue tv = arr[i];
                    short code = tv.TypeCode;
                    if (code == (short)LispDataType.ListBegin)
                    {
                        var nums = new List<double>();
                        int j = i + 1;
                        bool bad = false;
                        while (j < arr.Length && arr[j].TypeCode != (short)LispDataType.ListEnd)
                        {
                            if (arr[j].TypeCode == (short)LispDataType.ListBegin) { bad = true; break; }
                            double d;
                            if (!Lisp.TryReal(args, j, out d)) { bad = true; break; }
                            nums.Add(d);
                            j++;
                        }
                        if (bad || nums.Count < 2 || nums.Count > 3)
                        {
                            Lisp.Write(Tag + "xdata 点表只支持 2 或 3 个数字");
                            return Lisp.ToNil();
                        }
                        values.Add(new TypedValue(1010, new CadPoint3d(nums[0], nums[1], nums.Count > 2 ? nums[2] : 0)));
                        i = j; // 落在 ListEnd，循环末尾 i++ 跳过
                        continue;
                    }
                    if (code == (short)LispDataType.Nil || tv.Value == null) { values.Add(new TypedValue(1071, 0)); continue; }
                    if (code == (short)LispDataType.T_atom) { values.Add(new TypedValue(1071, 1)); continue; }
                    object v = tv.Value;
                    if (v is int || v is short || v is long || v is byte)
                    {
                        long lv = Convert.ToInt64(v, CultureInfo.InvariantCulture);
                        if (lv >= short.MinValue && lv <= short.MaxValue) values.Add(new TypedValue(1070, (short)lv));
                        else values.Add(new TypedValue(1071, (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, lv))));
                        continue;
                    }
                    if (v is double) { values.Add(new TypedValue(1040, (double)v)); continue; }
                    if (v is float) { values.Add(new TypedValue(1040, (double)(float)v)); continue; }
                    values.Add(new TypedValue(1000, Lisp.Text(tv) ?? string.Empty));
                }

                try
                {
                    Database db = doc.Database;
                    ObjectId id = ResolveHandle(db, handle);
                    if (id.IsNull) return Lisp.ToNil();
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var ent = tr.GetObject(id, OpenMode.ForWrite) as Entity;
                        if (ent == null) return Lisp.ToNil();
                        var rat = (CadRegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
                        if (!rat.Has(app))
                        {
                            rat.UpgradeOpen();
                            var rec = new CadRegAppTableRecord();
                            rec.Name = app;
                            rat.Add(rec);
                            tr.AddNewlyCreatedDBObject(rec, true);
                        }
                        ent.XData = new ResultBuffer(values.ToArray());
                        tr.Commit();
                        return Lisp.ToT();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "写扩展数据失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-xdata-set", ex);
        }
    }

        /// <summary>
        /// (fdcl:cad-xdata-get 句柄 ["APPNAME"]) → 嵌套列表：每项 (应用名 类型码 "值") / nil。
        /// 传应用名时只看该应用的数据；1010 点值序列化为 "x,y,z"。
        /// </summary>
        [LispFunction("fdcl:cad-xdata-get")]
        public static ResultBuffer CadXDataGet(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string handle = Lisp.Text(args, 0, null);
                string app = (Lisp.Text(args, 1, null) ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(handle)) return Lisp.ToNil();
                try
                {
                    Database db = doc.Database;
                    ObjectId id = ResolveHandle(db, handle);
                    if (id.IsNull) return Lisp.ToNil();
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (ent == null) return Lisp.ToNil();
                        ResultBuffer xd = ent.XData;
                        if (xd == null)
                        {
                            tr.Commit();
                            return Lisp.ToNil();
                        }
                        string currentApp = null;
                        var rows = new List<object>();
                        foreach (TypedValue tv in xd.AsArray())
                        {
                            if (tv.TypeCode == 1001)
                            {
                                currentApp = Lisp.Text(tv) ?? string.Empty;
                                continue;
                            }
                            if (currentApp == null) continue;
                            if (app.Length > 0 && !string.Equals(currentApp, app, StringComparison.OrdinalIgnoreCase)) continue;
                            string val;
                            if (tv.TypeCode == 1010 && tv.Value is CadPoint3d) val = FmtPt((CadPoint3d)tv.Value);
                            else val = Lisp.Text(tv) ?? string.Empty;
                            rows.Add(new object[] { currentApp, tv.TypeCode.ToString(CultureInfo.InvariantCulture), val });
                        }
                        tr.Commit();
                        return rows.Count > 0 ? Lisp.ToNestedList(rows) : Lisp.ToNil();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "读扩展数据失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-xdata-get", ex);
        }
    }

        /// <summary>(fdcl:cad-xdata-clear 句柄 ["APPNAME"]) → 清空全部或指定应用的扩展数据，返回 T / nil。</summary>
        [LispFunction("fdcl:cad-xdata-clear")]
        public static ResultBuffer CadXDataClear(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string handle = Lisp.Text(args, 0, null);
                string app = (Lisp.Text(args, 1, null) ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(handle)) return Lisp.ToNil();
                try
                {
                    Database db = doc.Database;
                    ObjectId id = ResolveHandle(db, handle);
                    if (id.IsNull) return Lisp.ToNil();
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var ent = tr.GetObject(id, OpenMode.ForWrite) as Entity;
                        if (ent == null) return Lisp.ToNil();
                        ResultBuffer xd = ent.XData;
                        if (xd == null)
                        {
                            tr.Commit();
                            return Lisp.ToT();
                        }
                        if (app.Length == 0)
                        {
                            ent.XData = null;
                        }
                        else
                        {
                            var kept = new List<TypedValue>();
                            bool skipping = false;
                            foreach (TypedValue tv in xd.AsArray())
                            {
                                if (tv.TypeCode == 1001)
                                {
                                    string appName = Lisp.Text(tv) ?? string.Empty;
                                    skipping = string.Equals(appName, app, StringComparison.OrdinalIgnoreCase);
                                    if (!skipping) kept.Add(tv);
                                    continue;
                                }
                                if (!skipping) kept.Add(tv);
                            }
                            ent.XData = kept.Count > 0 ? new ResultBuffer(kept.ToArray()) : null;
                        }
                        tr.Commit();
                        return Lisp.ToT();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "清扩展数据失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-xdata-clear", ex);
        }
    }

        // ================= 符号表（线型 / 文字样式 / 标注样式） =================

        private static ResultBuffer SymbolTableNames(Document doc, ObjectId tableId)
        {
            try
            {
                Database db = doc.Database;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    var table = (CadSymbolTable)tr.GetObject(tableId, OpenMode.ForRead);
                    var names = new List<string>();
                    foreach (ObjectId id in table)
                    {
                        var rec = tr.GetObject(id, OpenMode.ForRead) as CadSymbolTableRecord;
                        if (rec != null && !string.IsNullOrEmpty(rec.Name)) names.Add(rec.Name);
                    }
                    tr.Commit();
                    return names.Count > 0 ? Lisp.ToStrList(names) : Lisp.ToNil();
                }
            }
            catch (Exception ex)
            {
                Lisp.Write(Tag + "读取符号表失败：" + ex.Message);
                return Lisp.ToNil();
            }
        }

        /// <summary>(fdcl:cad-linetypes) → 线型名列表。</summary>
        [LispFunction("fdcl:cad-linetypes")]
        public static ResultBuffer CadLinetypes(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                return SymbolTableNames(doc, doc.Database.LinetypeTableId);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-linetypes", ex);
        }
    }

        /// <summary>(fdcl:cad-textstyles) → 文字样式名列表。</summary>
        [LispFunction("fdcl:cad-textstyles")]
        public static ResultBuffer CadTextStyles(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                return SymbolTableNames(doc, doc.Database.TextStyleTableId);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-textstyles", ex);
        }
    }

        /// <summary>(fdcl:cad-dimstyles) → 标注样式名列表。</summary>
        [LispFunction("fdcl:cad-dimstyles")]
        public static ResultBuffer CadDimStyles(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                return SymbolTableNames(doc, doc.Database.DimStyleTableId);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-dimstyles", ex);
        }
    }

        /// <summary>(fdcl:cad-linetype-load "线型名" "acadiso.lin 路径") → 从线型文件加载，返回 T / nil。</summary>
        [LispFunction("fdcl:cad-linetype-load")]
        public static ResultBuffer CadLinetypeLoad(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string name = (Lisp.Text(args, 0, null) ?? string.Empty).Trim();
                string file = Lisp.Text(args, 1, null);
                if (name.Length == 0 || string.IsNullOrEmpty(file)) return Lisp.ToNil();
                if (!File.Exists(file))
                {
                    Lisp.Write(Tag + "线型文件不存在：" + file);
                    return Lisp.ToNil();
                }
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var ltt = (CadLinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
                        bool exists = ltt.Has(name);
                        tr.Commit();
                        if (exists) return Lisp.ToT();
                    }
                    db.LoadLineTypeFile(name, file);
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var ltt = (CadLinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
                        bool ok = ltt.Has(name);
                        tr.Commit();
                        if (!ok) Lisp.Write(Tag + "线型文件中找不到定义：" + name);
                        return ok ? Lisp.ToT() : Lisp.ToNil();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "加载线型失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-linetype-load", ex);
        }
    }

        /// <summary>(fdcl:cad-layer-rename "旧名" "新名") → 重命名图层，返回 T / nil。</summary>
        [LispFunction("fdcl:cad-layer-rename")]
        public static ResultBuffer CadLayerRename(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string oldName = (Lisp.Text(args, 0, null) ?? string.Empty).Trim();
                string newName = (Lisp.Text(args, 1, null) ?? string.Empty).Trim();
                if (oldName.Length == 0 || newName.Length == 0) return Lisp.ToNil();
                if (string.Equals(oldName, "0", StringComparison.OrdinalIgnoreCase))
                {
                    Lisp.Write(Tag + "0 图层不能重命名");
                    return Lisp.ToNil();
                }
                if (newName.IndexOfAny(new[] { '<', '>', '/', '\\', '"', ':', ';', '?', '*', '|', ',', '=' }) >= 0)
                {
                    Lisp.Write(Tag + "图层名包含非法字符：" + newName);
                    return Lisp.ToNil();
                }
                if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)) return Lisp.ToT();
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var lt = (CadLayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                        if (!lt.Has(oldName)) return Lisp.ToNil();
                        if (lt.Has(newName))
                        {
                            Lisp.Write(Tag + "目标图层已存在：" + newName);
                            return Lisp.ToNil();
                        }
                        var ltr = tr.GetObject(lt[oldName], OpenMode.ForWrite) as CadLayerTableRecord;
                        if (ltr == null) return Lisp.ToNil();
                        ltr.Name = newName;
                        tr.Commit();
                        return Lisp.ToT();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "重命名图层失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-layer-rename", ex);
        }
    }

        // ================= 布局 / 视图 =================

        /// <summary>(fdcl:cad-layouts) → 布局名列表（含 Model）。</summary>
        [LispFunction("fdcl:cad-layouts")]
        public static ResultBuffer CadLayouts(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var dict = (CadDBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                        var names = new List<string>();
                        foreach (DictionaryEntry entry in dict)
                        {
                            var layout = tr.GetObject((ObjectId)entry.Value, OpenMode.ForRead) as CadLayout;
                            if (layout != null && !string.IsNullOrEmpty(layout.LayoutName)) names.Add(layout.LayoutName);
                        }
                        tr.Commit();
                        return names.Count > 0 ? Lisp.ToStrList(names) : Lisp.ToNil();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "读取布局失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-layouts", ex);
        }
    }

        /// <summary>(fdcl:cad-layout) → 当前布局名；(fdcl:cad-layout "Layout1") → 切换布局，返回 T / nil。</summary>
        [LispFunction("fdcl:cad-layout")]
        public static ResultBuffer CadLayout(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string name = (Lisp.Text(args, 0, null) ?? string.Empty).Trim();
                if (name.Length == 0)
                {
                    string cur = SysVarText("CTAB");
                    return string.IsNullOrEmpty(cur) ? Lisp.ToNil() : Lisp.ToStr(cur);
                }
                try
                {
                    Database db = doc.Database;
                    string actual = null;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var dict = (CadDBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                        foreach (DictionaryEntry entry in dict)
                        {
                            var layout = tr.GetObject((ObjectId)entry.Value, OpenMode.ForRead) as CadLayout;
                            if (layout != null && string.Equals(layout.LayoutName, name, StringComparison.OrdinalIgnoreCase))
                            {
                                actual = layout.LayoutName;
                                break;
                            }
                        }
                        tr.Commit();
                    }
                    if (actual == null)
                    {
                        Lisp.Write(Tag + "找不到布局：" + name);
                        return Lisp.ToNil();
                    }
                    AcApp.SetSystemVariable("CTAB", actual);
                    return Lisp.ToT();
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "切换布局失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-layout", ex);
        }
    }

        /// <summary>(fdcl:cad-view) → 当前视图关联表：center、height、width、direction、target、perspective。</summary>
        [LispFunction("fdcl:cad-view")]
        public static ResultBuffer CadView(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                try
                {
                    var v = doc.Editor.GetCurrentView();
                    var pairs = new List<KeyValuePair<string, string>>();
                    pairs.Add(P("center", Fmt(v.CenterPoint.X) + "," + Fmt(v.CenterPoint.Y)));
                    pairs.Add(P("height", Fmt(v.Height)));
                    pairs.Add(P("width", Fmt(v.Width)));
                    pairs.Add(P("direction", Fmt(v.ViewDirection.X) + "," + Fmt(v.ViewDirection.Y) + "," + Fmt(v.ViewDirection.Z)));
                    pairs.Add(P("target", FmtPt(v.Target)));
                    pairs.Add(P("perspective", v.PerspectiveEnabled ? "1" : "0"));
                    return Lisp.ToPairList(pairs);
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "读取视图失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-view", ex);
        }
    }

        /// <summary>
        /// (fdcl:cad-view-set 中心X 中心Y 视图高度 [视图宽度]) → 设置当前视图，返回 T / nil。
        /// 不传宽度时按当前宽高比换算。
        /// </summary>
        [LispFunction("fdcl:cad-view-set")]
        public static ResultBuffer CadViewSet(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                double cx, cy, height;
                if (!Lisp.TryReal(args, 0, out cx) || !Lisp.TryReal(args, 1, out cy)
                    || !Lisp.TryReal(args, 2, out height) || height <= 0)
                    return Lisp.ToNil();
                double width;
                if (!Lisp.TryReal(args, 3, out width)) width = 0;
                try
                {
                    var v = doc.Editor.GetCurrentView();
                    double ratio = (v.Height > 0 && v.Width > 0) ? v.Width / v.Height : 1.6;
                    v.CenterPoint = new CadPoint2d(cx, cy);
                    v.Height = height;
                    v.Width = width > 0 ? width : height * ratio;
                    doc.Editor.SetCurrentView(v);
                    return Lisp.ToT();
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "设置视图失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-view-set", ex);
        }
    }

        // ================= 图形文件打开 / 另存 =================

        /// <summary>(fdcl:cad-open "完整路径.dwg") → 在 CAD 中打开已有图形，返回 T / nil。</summary>
        [LispFunction("fdcl:cad-open")]
        public static ResultBuffer CadOpen(ResultBuffer args)
        {
        try
        {

                string path = Lisp.Text(args, 0, null);
                if (string.IsNullOrEmpty(path)) return Lisp.ToNil();
                try
                {
                    string full = Path.GetFullPath(path.Trim());
                    if (!File.Exists(full))
                    {
                        Lisp.Write(Tag + "文件不存在：" + full);
                        return Lisp.ToNil();
                    }
                    CadDocumentCollectionExtension.Open(AcApp.DocumentManager, full, false);
                    return Lisp.ToT();
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "打开图形失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-open", ex);
        }
    }

        /// <summary>(fdcl:cad-saveas "路径.dwg") → 当前图形另存为指定文件，返回 T / nil。</summary>
        [LispFunction("fdcl:cad-saveas")]
        public static ResultBuffer CadSaveAs(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string path = Lisp.Text(args, 0, null);
                if (string.IsNullOrEmpty(path)) return Lisp.ToNil();
                try
                {
                    string full = Path.GetFullPath(path.Trim());
                    if (string.IsNullOrEmpty(Path.GetExtension(full))) full += ".dwg";
                    string dir = Path.GetDirectoryName(full);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Lisp.Write(Tag + "目标目录不存在：" + dir);
                        return Lisp.ToNil();
                    }
                    doc.Database.SaveAs(full, CadDwgVersion.Current);
                    return Lisp.ToT();
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "另存图形失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-saveas", ex);
        }
    }

        // ================= 几何辅助（v3，纯计算，不依赖活动文档） =================

        private static bool TryReadPoint(ResultBuffer args, int index, out double x, out double y)
        {
            x = y = 0;
            return Lisp.TryReal(args, index, out x) && Lisp.TryReal(args, index + 1, out y);
        }

        // 纯数学核心单独抽出（自检可绕过 ResultBuffer 直接验证）
        internal static double GeomDist(double x1, double y1, double x2, double y2)
        {
            double dx = x2 - x1, dy = y2 - y1;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>点1指向点2的方向角（度，逆时针 0–360）；两点重合返回 false。</summary>
        internal static bool TryGeomAngle(double x1, double y1, double x2, double y2, out double deg)
        {
            deg = 0;
            if (Math.Abs(x2 - x1) < 1e-12 && Math.Abs(y2 - y1) < 1e-12) return false;
            double raw = Math.Atan2(y2 - y1, x2 - x1) * Rad2Deg;
            if (raw < 0) raw += 360.0;
            deg = Math.Round(raw, 9);
            if (deg >= 360.0) deg = 0;
            return true;
        }

        internal static void GeomPolar(double x, double y, double deg, double dist, out double px, out double py)
        {
            double rad = deg * Deg2Rad;
            px = x + dist * Math.Cos(rad);
            py = y + dist * Math.Sin(rad);
        }

        internal static void GeomMid(double x1, double y1, double x2, double y2, out double mx, out double my)
        {
            mx = (x1 + x2) / 2.0;
            my = (y1 + y2) / 2.0;
        }

        /// <summary>(fdcl:cad-geom-dist x1 y1 x2 y2) → 两点距离（实数）。</summary>
        [LispFunction("fdcl:cad-geom-dist")]
        public static ResultBuffer CadGeomDist(ResultBuffer args)
        {
        try
        {

                double x1, y1, x2, y2;
                if (!TryReadPoint(args, 0, out x1, out y1) || !TryReadPoint(args, 2, out x2, out y2))
                    return Lisp.ToNil();
                return Lisp.ToReal(GeomDist(x1, y1, x2, y2));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-geom-dist", ex);
        }
    }

        /// <summary>(fdcl:cad-geom-angle x1 y1 x2 y2) → 点1指向点2的方向角（度，逆时针 0–360）。</summary>
        [LispFunction("fdcl:cad-geom-angle")]
        public static ResultBuffer CadGeomAngle(ResultBuffer args)
        {
        try
        {

                double x1, y1, x2, y2, deg;
                if (!TryReadPoint(args, 0, out x1, out y1) || !TryReadPoint(args, 2, out x2, out y2)
                    || !TryGeomAngle(x1, y1, x2, y2, out deg))
                    return Lisp.ToNil();
                return Lisp.ToReal(deg);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-geom-angle", ex);
        }
    }

        /// <summary>(fdcl:cad-geom-polar x y 角度 距离) → 极坐标点 "x,y,z"。</summary>
        [LispFunction("fdcl:cad-geom-polar")]
        public static ResultBuffer CadGeomPolar(ResultBuffer args)
        {
        try
        {

                double x, y, deg, dist, px, py;
                if (!TryReadPoint(args, 0, out x, out y)
                    || !Lisp.TryReal(args, 2, out deg) || !Lisp.TryReal(args, 3, out dist))
                    return Lisp.ToNil();
                GeomPolar(x, y, deg, dist, out px, out py);
                return Lisp.ToStr(FmtPt(new CadPoint3d(px, py, 0)));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-geom-polar", ex);
        }
    }

        /// <summary>(fdcl:cad-geom-mid x1 y1 x2 y2) → 两点中点 "x,y,z"。</summary>
        [LispFunction("fdcl:cad-geom-mid")]
        public static ResultBuffer CadGeomMid(ResultBuffer args)
        {
        try
        {

                double x1, y1, x2, y2, mx, my;
                if (!TryReadPoint(args, 0, out x1, out y1) || !TryReadPoint(args, 2, out x2, out y2))
                    return Lisp.ToNil();
                GeomMid(x1, y1, x2, y2, out mx, out my);
                return Lisp.ToStr(FmtPt(new CadPoint3d(mx, my, 0)));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-geom-mid", ex);
        }
    }

        // ================= 标注（v3） =================

        /// <summary>(fdcl:cad-add-dimlinear x1 y1 x2 y2 尺寸线x 尺寸线y [旋转角度] [文字]) → 线性标注句柄。</summary>
        [LispFunction("fdcl:cad-add-dimlinear")]
        public static ResultBuffer CadAddDimLinear(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                double x1, y1, x2, y2, dx, dy;
                if (!TryReadPoint(args, 0, out x1, out y1) || !TryReadPoint(args, 2, out x2, out y2)
                    || !TryReadPoint(args, 4, out dx, out dy))
                    return Lisp.ToNil();
                double rotation = Lisp.Real(args, 6, 0.0);
                string text = Lisp.Text(args, 7, null) ?? string.Empty;
                ObjectId styleId = doc.Database.Dimstyle;
                return AppendToModelSpace(doc, (ms, tr) =>
                    new CadRotatedDimension(rotation * Deg2Rad,
                        new CadPoint3d(x1, y1, 0), new CadPoint3d(x2, y2, 0), new CadPoint3d(dx, dy, 0),
                        text, styleId));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-add-dimlinear", ex);
        }
    }

        /// <summary>(fdcl:cad-add-dimaligned x1 y1 x2 y2 尺寸线x 尺寸线y [文字]) → 对齐标注句柄。</summary>
        [LispFunction("fdcl:cad-add-dimaligned")]
        public static ResultBuffer CadAddDimAligned(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                double x1, y1, x2, y2, dx, dy;
                if (!TryReadPoint(args, 0, out x1, out y1) || !TryReadPoint(args, 2, out x2, out y2)
                    || !TryReadPoint(args, 4, out dx, out dy))
                    return Lisp.ToNil();
                string text = Lisp.Text(args, 6, null) ?? string.Empty;
                ObjectId styleId = doc.Database.Dimstyle;
                return AppendToModelSpace(doc, (ms, tr) =>
                    new CadAlignedDimension(new CadPoint3d(x1, y1, 0), new CadPoint3d(x2, y2, 0),
                        new CadPoint3d(dx, dy, 0), text, styleId));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-add-dimaligned", ex);
        }
    }

        /// <summary>(fdcl:cad-add-dimradial cx cy 半径 角度 [引线长] [文字]) → 半径标注句柄。</summary>
        [LispFunction("fdcl:cad-add-dimradial")]
        public static ResultBuffer CadAddDimRadial(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                double cx, cy, r, angDeg;
                if (!TryReadPoint(args, 0, out cx, out cy) || !Lisp.TryReal(args, 2, out r) || r <= 0
                    || !Lisp.TryReal(args, 3, out angDeg))
                    return Lisp.ToNil();
                double leader = Lisp.Real(args, 4, r * 0.5);
                if (leader <= 0) leader = r * 0.5;
                string text = Lisp.Text(args, 5, null);
                double rad = angDeg * Deg2Rad;
                var center = new CadPoint3d(cx, cy, 0);
                var chord = new CadPoint3d(cx + r * Math.Cos(rad), cy + r * Math.Sin(rad), 0);
                ObjectId styleId = doc.Database.Dimstyle;
                return AppendToModelSpace(doc, (ms, tr) =>
                    new CadRadialDimension(center, chord, leader, text ?? string.Empty, styleId));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-add-dimradial", ex);
        }
    }

        // ================= 查询 / 批量修改 / 外部参照（v3） =================

        /// <summary>(fdcl:cad-entity-bounds "句柄") → 实体包围盒 "minx,miny,maxx,maxy"；无范围返回 nil。</summary>
        [LispFunction("fdcl:cad-entity-bounds")]
        public static ResultBuffer CadEntityBounds(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string handle = Lisp.Text(args, 0, null);
                if (string.IsNullOrEmpty(handle)) return Lisp.ToNil();
                Database db = doc.Database;
                ObjectId id = ResolveHandle(db, handle);
                if (id.IsNull) return Lisp.ToNil();
                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (ent == null) return Lisp.ToNil();
                        CadExtents3d ext;
                        try { ext = ent.GeometricExtents; }
                        catch { return Lisp.ToNil(); }
                        tr.Commit();
                        return Lisp.ToStr(Fmt(ext.MinPoint.X) + "," + Fmt(ext.MinPoint.Y) + ","
                                          + Fmt(ext.MaxPoint.X) + "," + Fmt(ext.MaxPoint.Y));
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "读取实体范围失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-entity-bounds", ex);
        }
    }

        /// <summary>(fdcl:cad-replace-text "旧" "新" [类型过滤] [图层过滤]) → 替换的实体数（未命中 nil）。</summary>
        [LispFunction("fdcl:cad-replace-text")]
        public static ResultBuffer CadReplaceText(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string oldText = Lisp.Text(args, 0, null);
                string newText = Lisp.Text(args, 1, null);
                if (string.IsNullOrEmpty(oldText) || newText == null) return Lisp.ToNil();
                string typeFilter = Lisp.Text(args, 2, null);
                if (string.IsNullOrEmpty(typeFilter)) typeFilter = "TEXT,MTEXT";
                string layerFilter = Lisp.Text(args, 3, null);
                Database db = doc.Database;
                int replaced = 0;
                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        foreach (ObjectId id in ModelSpaceIds(tr, db))
                        {
                            CadDBObject obj;
                            try { obj = tr.GetObject(id, OpenMode.ForRead); }
                            catch { continue; }
                            if (obj == null || !MatchesType(obj.GetType().Name, typeFilter)) continue;
                            var ent = obj as Entity;
                            if (ent == null) continue;
                            if (!string.IsNullOrEmpty(layerFilter) && !MatchesList(ent.Layer, layerFilter)) continue;
                            var text = obj as CadDBText;
                            var mtext = obj as CadMText;
                            string current = text != null ? text.TextString : (mtext != null ? mtext.Contents : null);
                            if (current == null || current.IndexOf(oldText, StringComparison.Ordinal) < 0) continue;
                            string updated = current.Replace(oldText, newText);
                            try
                            {
                                ent.UpgradeOpen();
                                if (text != null) text.TextString = updated;
                                else mtext.Contents = updated;
                                replaced++;
                            }
                            catch { }
                        }
                        tr.Commit();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "批量替换文字失败：" + ex.Message);
                    return Lisp.ToNil();
                }
                return replaced > 0 ? Lisp.ToInt(replaced) : Lisp.ToNil();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-replace-text", ex);
        }
    }

        /// <summary>(fdcl:cad-set-layer 句柄表 "图层名") → 批量改图层，返回实际改动数（未改动 nil）。</summary>
        [LispFunction("fdcl:cad-set-layer")]
        public static ResultBuffer CadSetLayer(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string[] handles = Lisp.StringList(args, 0);
                string layer = (Lisp.Text(args, 1, null) ?? string.Empty).Trim();
                if (handles == null || handles.Length == 0 || layer.Length == 0) return Lisp.ToNil();
                Database db = doc.Database;
                int changed = 0;
                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var lt = (CadLayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                        if (!lt.Has(layer))
                        {
                            Lisp.Write(Tag + "找不到图层：" + layer);
                            return Lisp.ToNil();
                        }
                        foreach (string handle in handles)
                        {
                            ObjectId id = ResolveHandle(db, handle);
                            if (id.IsNull) continue;
                            try
                            {
                                var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                                if (ent == null) continue;
                                if (string.Equals(ent.Layer, layer, StringComparison.OrdinalIgnoreCase)) continue;
                                ent.UpgradeOpen();
                                ent.Layer = layer;
                                changed++;
                            }
                            catch { }
                        }
                        tr.Commit();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "批量改图层失败：" + ex.Message);
                    return Lisp.ToNil();
                }
                return changed > 0 ? Lisp.ToInt(changed) : Lisp.ToNil();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-set-layer", ex);
        }
    }

        /// <summary>(fdcl:cad-block-rename "旧名" "新名") → 重命名块定义，返回 T / nil。</summary>
        [LispFunction("fdcl:cad-block-rename")]
        public static ResultBuffer CadBlockRename(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string oldName = (Lisp.Text(args, 0, null) ?? string.Empty).Trim();
                string newName = (Lisp.Text(args, 1, null) ?? string.Empty).Trim();
                if (oldName.Length == 0 || newName.Length == 0) return Lisp.ToNil();
                if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)) return Lisp.ToT();
                if (IsProtectedBlockName(newName))
                {
                    Lisp.Write(Tag + "块名不能以 * 开头（布局/匿名块保留）：" + newName);
                    return Lisp.ToNil();
                }
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        if (!bt.Has(oldName) || bt.Has(newName)) return Lisp.ToNil();
                        var rec = tr.GetObject(bt[oldName], OpenMode.ForWrite) as CadBlockTableRecord;
                        if (rec == null || rec.IsLayout || rec.IsFromExternalReference) return Lisp.ToNil();
                        rec.Name = newName;
                        tr.Commit();
                        return Lisp.ToT();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "重命名块失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-block-rename", ex);
        }
    }

        /// <summary>(fdcl:cad-block-entities "块名") → 块定义内实体句柄列表；块不存在返回 nil。</summary>
        [LispFunction("fdcl:cad-block-entities")]
        public static ResultBuffer CadBlockEntities(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string name = (Lisp.Text(args, 0, null) ?? string.Empty).Trim();
                if (name.Length == 0) return Lisp.ToNil();
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        if (!bt.Has(name)) return Lisp.ToNil();
                        var rec = tr.GetObject(bt[name], OpenMode.ForRead) as CadBlockTableRecord;
                        if (rec == null) return Lisp.ToNil();
                        var handles = new List<string>();
                        foreach (ObjectId id in rec) handles.Add(id.Handle.ToString());
                        tr.Commit();
                        return handles.Count > 0 ? Lisp.ToStrList(handles) : Lisp.ToNil();
                    }
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "读取块内实体失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-block-entities", ex);
        }
    }

        /// <summary>(fdcl:cad-xrefs) → 外部参照表：每项 (块名 路径 叠加"1/0" 已卸载"1/0")。</summary>
        [LispFunction("fdcl:cad-xrefs")]
        public static ResultBuffer CadXrefs(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                try
                {
                    var rows = new List<object>();
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        foreach (ObjectId bid in bt)
                        {
                            var rec = tr.GetObject(bid, OpenMode.ForRead) as CadBlockTableRecord;
                            if (rec == null || !rec.IsFromExternalReference) continue;
                            rows.Add(new object[]
                            {
                                rec.Name ?? string.Empty,
                                rec.PathName ?? string.Empty,
                                rec.IsFromOverlayReference ? "1" : "0",
                                rec.IsUnloaded ? "1" : "0"
                            });
                        }
                        tr.Commit();
                    }
                    return rows.Count > 0 ? Lisp.ToNestedList(rows) : Lisp.ToNil();
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "读取外部参照失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-xrefs", ex);
        }
    }

        /// <summary>(fdcl:cad-xref-attach "dwg路径" ["块名"] x y [缩放] [旋转角度]) → 附着外部参照，返回块参照句柄。</summary>
        [LispFunction("fdcl:cad-xref-attach")]
        public static ResultBuffer CadXrefAttach(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string path = (Lisp.Text(args, 0, null) ?? string.Empty).Trim();
                if (path.Length == 0) return Lisp.ToNil();
                string blockName = (Lisp.Text(args, 1, null) ?? string.Empty).Trim();
                double x, y;
                if (!TryReadPoint(args, 2, out x, out y)) return Lisp.ToNil();
                double scale = Lisp.Real(args, 4, 1.0);
                if (scale <= 0) scale = 1.0;
                double rotation = Lisp.Real(args, 5, 0.0);
                try
                {
                    string full = Path.GetFullPath(path);
                    if (!File.Exists(full))
                    {
                        Lisp.Write(Tag + "找不到外部参照文件：" + full);
                        return Lisp.ToNil();
                    }
                    if (blockName.Length == 0) blockName = Path.GetFileNameWithoutExtension(full);
                    if (IsProtectedBlockName(blockName))
                    {
                        Lisp.Write(Tag + "块名不能以 * 开头（布局/匿名块保留）：" + blockName);
                        return Lisp.ToNil();
                    }
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        bool exists = bt.Has(blockName);
                        tr.Commit();
                        if (exists)
                        {
                            Lisp.Write(Tag + "块名已存在：" + blockName);
                            return Lisp.ToNil();
                        }
                    }
                    ObjectId xrefId = db.AttachXref(full, blockName);
                    if (xrefId.IsNull)
                    {
                        Lisp.Write(Tag + "附着外部参照失败：" + full);
                        return Lisp.ToNil();
                    }
                    ObjectId result = ObjectId.Null;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var br = new CadBlockReference(new CadPoint3d(x, y, 0), xrefId);
                        if (Math.Abs(scale - 1.0) > 1e-9) br.ScaleFactors = new CadScale3d(scale, scale, scale);
                        if (Math.Abs(rotation) > 1e-9) br.Rotation = rotation * Deg2Rad;
                        var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        var ms = (CadBlockTableRecord)tr.GetObject(bt[CadBlockTableRecord.ModelSpace], OpenMode.ForWrite);
                        result = ms.AppendEntity(br);
                        tr.AddNewlyCreatedDBObject(br, true);
                        tr.Commit();
                    }
                    return Lisp.ToStr(result.Handle.ToString());
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "附着外部参照失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-xref-attach", ex);
        }
    }

        /// <summary>(fdcl:cad-xref-detach "块名") → 拆离外部参照（先删掉所有块参照），返回 T / nil。</summary>
        [LispFunction("fdcl:cad-xref-detach")]
        public static ResultBuffer CadXrefDetach(ResultBuffer args)
        {
        try
        {

                Document doc = ActiveDoc();
                if (doc == null) return NoDoc();
                string name = (Lisp.Text(args, 0, null) ?? string.Empty).Trim();
                if (name.Length == 0) return Lisp.ToNil();
                try
                {
                    Database db = doc.Database;
                    ObjectId xrefId = ObjectId.Null;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var bt = (CadBlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        if (!bt.Has(name)) return Lisp.ToNil();
                        var rec = tr.GetObject(bt[name], OpenMode.ForRead) as CadBlockTableRecord;
                        if (rec == null || !rec.IsFromExternalReference)
                        {
                            Lisp.Write(Tag + "不是外部参照：" + name);
                            return Lisp.ToNil();
                        }
                        xrefId = rec.ObjectId;
                        tr.Commit();
                    }
                    db.DetachXref(xrefId);
                    return Lisp.ToT();
                }
                catch (Exception ex)
                {
                    Lisp.Write(Tag + "拆离外部参照失败（可能仍被块参照引用）：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:cad-xref-detach", ex);
        }
    }
    }
}
