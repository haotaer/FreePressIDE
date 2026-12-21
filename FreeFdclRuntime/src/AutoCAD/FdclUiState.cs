using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
// 平台命名空间（Autodesk.AutoCAD / ZwSoft.ZwCAD / Gssoft.Gscad）由 PlatformUsings.cs 统一映射。

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// FDCL 动态界面（fdcl:ui-*）的 v2 扩展：声明式建界面、状态快照 / 回填、批量操作、
    /// 值持久化、窗口几何记忆、系统文件对话框、剪贴板。
    /// 所有原语在「独立宿主」和「进程内」两种模式下都工作：
    ///   宿主在线 → 走 IPC（snapshot / restore / batch / bounds / file）；
    ///   进程内或表单未显示 → 直接操作 FdclFormHost / 模型，语义一致。
    /// </summary>
    public static partial class FdclUiApi
    {
        /// <summary>IPC 负载内的字段分隔符（Unit Separator）与记录分隔符（Record Separator）。</summary>
        private const char IpcFieldSep = '\u001f';
        private const char IpcRecordSep = '\u001e';

        // ---------------- 声明式建界面 ----------------

        /// <summary>
        /// (fdcl:ui-spec 表单 '(("label" "标题" 16 14 240 22 "参数设置")
        ///                      ("textbox" "len" 16 44 180 28 "100" "placeholder=毫米")
        ///                      ("button" "ok" 250 200 90 32 "确定" "accent=#22C55E")))
        /// 一条规格 = (类型 键 x y 宽 高 [文本] [属性=值 ...])，等价于连调 fdcl:ui-add；返回新增个数。
        /// </summary>
        [LispFunction("fdcl:ui-spec")]
        public static ResultBuffer UiSpec(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-spec", args);
                string formKey;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();
                if (form.Shown)
                {
                    Lisp.Write("; fdcl:ui-spec: 窗口已显示，先 (fdcl:ui-close) 再重建控件");
                    return Lisp.ToNil();
                }

                TypedValue[] all = Lisp.Arr(args);
                int pos = a.Cursor;
                List<object> rows = ReadNode(all, ref pos);
                if (rows == null) return Lisp.ToNil();

                int added = 0;
                foreach (object row in rows)
                {
                    var cells = row as List<object>;
                    if (cells == null || cells.Count < 6) continue;
                    string typeName = TextOf(cells[0]).Trim();
                    string key = TextOf(cells[1]);
                    if (typeName.Length == 0 || key.Length == 0) continue;

                    var control = new FdclControl(ParseType(typeName)) { Key = key, Name = key };
                    control.Set("Left", RealOf(cells[2]));
                    control.Set("Top", RealOf(cells[3]));
                    control.Set("Width", RealOf(cells[4]));
                    control.Set("Height", RealOf(cells[5]));
                    if (cells.Count > 6)
                    {
                        string label = TextOf(cells[6]);
                        if (label.Length > 0) control.Set("Label", label);
                    }
                    for (int i = 7; i < cells.Count; i++)
                    {
                        string opt = TextOf(cells[i]);
                        int eq = opt.IndexOf('=');
                        if (eq <= 0) continue;
                        string name = opt.Substring(0, eq).Trim();
                        string value = opt.Substring(eq + 1).Trim();
                        if (name.Length == 0) continue;
                        object parsed = value;
                        double d;
                        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) parsed = d;
                        control.Set(name, parsed, "Fdcl");
                    }
                    form.Dialog.AddChild(control);
                    added++;
                }
                if (added > 0) form.ControlIndex = null;
                return added > 0 ? Lisp.ToInt(added) : Lisp.ToNil();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-spec", ex);
        }
    }

        // ---------------- 快照 / 回填 / 批量 ----------------

        /// <summary>
        /// (fdcl:ui-snapshot 表单 ["键" ...]) → (("键" "值") ...)
        /// 读出整张表单（或指定控件）的当前值；只有带值控件参与。
        /// </summary>
        [LispFunction("fdcl:ui-snapshot")]
        public static ResultBuffer UiSnapshot(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-snapshot", args);
                string formKey;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();

                string[] only = null;
                if (!a.Exhausted)
                {
                    only = Lisp.StringList(args, a.Cursor);
                }
                List<KeyValuePair<string, string>> pairs = CollectSnapshotPairs(form, only);
                return Lisp.ToPairList(pairs);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-snapshot", ex);
        }
    }

        /// <summary>
        /// (fdcl:ui-restore 表单 '(("键" "值") ...)) → 生效个数
        /// 把快照/保存的值一次性写回控件（下拉框支持索引或文本，复选框支持 1/0/t/nil）。
        /// </summary>
        [LispFunction("fdcl:ui-restore")]
        public static ResultBuffer UiRestore(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-restore", args);
                string formKey;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();

                TypedValue[] all = Lisp.Arr(args);
                int pos = a.Cursor;
                List<object> rows = ReadNode(all, ref pos);
                if (rows == null) return Lisp.ToNil();
                List<KeyValuePair<string, string>> pairs = ReadPairRows(rows);
                return Lisp.ToInt(ApplyPairs(form, pairs));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-restore", ex);
        }
    }

        /// <summary>
        /// (fdcl:ui-batch 表单 '(("set" "键" "属性" "值") ("value" "键" "值") ("progress" "键" "40")))
        /// 一次调用完成多条操作；独立宿主模式下合并成一趟 IPC，返回生效条数。
        /// </summary>
        [LispFunction("fdcl:ui-batch")]
        public static ResultBuffer UiBatch(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-batch", args);
                string formKey;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();

                TypedValue[] all = Lisp.Arr(args);
                int pos = a.Cursor;
                List<object> rows = ReadNode(all, ref pos);
                if (rows == null) return Lisp.ToNil();

                var ops = new List<string[]>();
                foreach (object row in rows)
                {
                    var cells = row as List<object>;
                    if (cells == null || cells.Count < 2) continue;
                    string op = TextOf(cells[0]).Trim().ToLowerInvariant();
                    if (op.Length == 0) continue;
                    string key = TextOf(cells[1]);
                    string prop = cells.Count > 2 ? TextOf(cells[2]) : string.Empty;
                    string value = cells.Count > 3 ? TextOf(cells[3]) : string.Empty;
                    if (op == "progress")
                    {
                        // ("progress" 键 值)：第三个位置就是数值
                        value = prop;
                        prop = string.Empty;
                    }
                    ops.Add(new[] { op, key, prop, value });
                }
                if (ops.Count == 0) return Lisp.ToInt(0);

                if (form.Ipc != null && form.Ipc.IsAlive)
                {
                    var records = new List<string>();
                    foreach (string[] op in ops)
                        records.Add(op[0] + IpcFieldSep + op[1] + IpcFieldSep + op[2] + IpcFieldSep + op[3]);
                    string reply = FdclIpc.Request(form.Ipc, "batch", records.ToArray());
                    int n = 0;
                    if (reply != null && int.TryParse(reply, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                    {
                        SyncModelFromOps(form, ops);
                        return Lisp.ToInt(n);
                    }
                    return Lisp.ToNil();
                }

                int applied = 0;
                foreach (string[] op in ops)
                    if (ApplyBatchOp(form, op[0], op[1], op[2], op[3])) applied++;
                return Lisp.ToInt(applied);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-batch", ex);
        }
    }

        // ---------------- 值 / 窗口几何持久化 ----------------

        /// <summary>
        /// (fdcl:ui-values-save 表单 [名称或路径]) → 写入的文件路径；失败返回 nil。
        /// 名称缺省用窗口标题；纯名称落在 %AppData%\FreePress\ui-state\&lt;名称&gt;.values.ini。
        /// </summary>
        [LispFunction("fdcl:ui-values-save")]
        public static ResultBuffer UiValuesSave(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-values-save", args);
                string formKey, name;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                a.TakeText(out name, true);
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();

                List<KeyValuePair<string, string>> pairs = CollectSnapshotPairs(form, null);
                if (pairs.Count == 0) return Lisp.ToNil();
                string path = ResolveStateFile(ProfileName(form, name), ".values.ini");
                string error;
                if (!SavePairsFile(path, pairs, out error))
                {
                    FdclSession.Log("ui-values-save 失败：" + error);
                    Lisp.Write("; fdcl:ui-values-save: " + error);
                    return Lisp.ToNil();
                }
                return Lisp.ToStr(path);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-values-save", ex);
        }
    }

        /// <summary>(fdcl:ui-values-load 表单 [名称或路径]) → 生效个数；文件不存在返回 nil。</summary>
        [LispFunction("fdcl:ui-values-load")]
        public static ResultBuffer UiValuesLoad(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-values-load", args);
                string formKey, name;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                a.TakeText(out name, true);
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();

                string path = ResolveStateFile(ProfileName(form, name), ".values.ini");
                List<KeyValuePair<string, string>> pairs;
                string error;
                if (!LoadPairsFile(path, out pairs, out error))
                {
                    FdclSession.Log("ui-values-load 跳过：" + error + "（" + path + "）");
                    return Lisp.ToNil();
                }
                return Lisp.ToInt(ApplyPairs(form, pairs));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-values-load", ex);
        }
    }

        /// <summary>
        /// (fdcl:ui-layout-save 表单 [名称或路径]) —— 记住窗口位置与尺寸（缺省名称用窗口标题），成功返回 T。
        /// 需在 ui-show 之后调用。
        /// </summary>
        [LispFunction("fdcl:ui-layout-save")]
        public static ResultBuffer UiLayoutSave(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-layout-save", args);
                string formKey, name;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                a.TakeText(out name, true);
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();

                string bounds = GetBounds(form);
                if (string.IsNullOrEmpty(bounds)) return Lisp.ToNil();
                string path = ResolveStateFile(ProfileName(form, name), ".layout.ini");
                try
                {
                    File.WriteAllText(path, bounds, new UTF8Encoding(false));
                    return Lisp.ToT();
                }
                catch (Exception ex)
                {
                    FdclSession.Log("ui-layout-save 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-layout-save", ex);
        }
    }

        /// <summary>(fdcl:ui-layout-restore 表单 [名称或路径]) —— 把上次记住的位置/尺寸套回窗口。</summary>
        [LispFunction("fdcl:ui-layout-restore")]
        public static ResultBuffer UiLayoutRestore(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-layout-restore", args);
                string formKey, name;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                a.TakeText(out name, true);
                UiForm form;
                if (!Forms.TryGetValue(formKey, out form)) return Lisp.ToNil();

                string path = ResolveStateFile(ProfileName(form, name), ".layout.ini");
                try
                {
                    if (!File.Exists(path)) return Lisp.ToNil();
                    string bounds = File.ReadAllText(path, Encoding.UTF8).Trim();
                    if (bounds.Length == 0) return Lisp.ToNil();
                    return SetBounds(form, bounds) ? Lisp.ToT() : Lisp.ToNil();
                }
                catch (Exception ex)
                {
                    FdclSession.Log("ui-layout-restore 失败：" + ex.Message);
                    return Lisp.ToNil();
                }
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-layout-restore", ex);
        }
    }

        // ---------------- 文件对话框 / 剪贴板 ----------------

        /// <summary>
        /// (fdcl:ui-file 表单 "open"|"save"|"folder" ["标题"] ["过滤器"] ["初始路径"]) → 路径或 nil
        /// 过滤器形如 "LISP 文件|*.lsp|所有文件|*.*"。
        /// 独立宿主在线时由宿主进程弹系统对话框（CAD 主线程不被模态阻塞），否则在进程内弹。
        /// </summary>
        [LispFunction("fdcl:ui-file")]
        public static ResultBuffer UiFile(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-file", args);
                string formKey, mode;
                if (!a.TakeText(out formKey)) return Lisp.ToNil();
                if (!a.TakeText(out mode, true) || string.IsNullOrEmpty(mode)) mode = "open";
                string title, filter, initial;
                a.TakeText(out title, true);
                a.TakeText(out filter, true);
                a.TakeText(out initial, true);

                mode = (mode ?? "open").Trim().ToLowerInvariant();
                if (mode == "dir" || mode == "directory") mode = "folder";
                if (mode != "open" && mode != "save" && mode != "folder") mode = "open";

                FdclIpcForm ipc = null;
                UiForm form;
                if (Forms.TryGetValue(formKey, out form) && form.Ipc != null && form.Ipc.IsAlive) ipc = form.Ipc;
                if (ipc == null) ipc = FindLiveIpc();
                if (ipc != null)
                {
                    string reply = FdclIpc.Request(ipc, "file", mode, title ?? string.Empty, filter ?? string.Empty, initial ?? string.Empty);
                    if (reply != null)
                        return string.IsNullOrEmpty(reply) ? Lisp.ToNil() : Lisp.ToStr(reply);
                }

                string picked = PickFileInProcess(mode, title, filter, initial);
                return string.IsNullOrEmpty(picked) ? Lisp.ToNil() : Lisp.ToStr(picked);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-file", ex);
        }
    }

        /// <summary>
        /// (fdcl:ui-clipboard) → 剪贴板文本（空返回 ""）；(fdcl:ui-clipboard "文本") → 写入并返回 T。
        /// </summary>
        [LispFunction("fdcl:ui-clipboard")]
        public static ResultBuffer UiClipboard(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl:ui-clipboard", args);
                string text;
                bool set = a.TakeText(out text, true);
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        if (set)
                        {
                            Clipboard.SetDataObject(text ?? string.Empty, true);
                            return Lisp.ToT();
                        }
                        if (!Clipboard.ContainsText()) return Lisp.ToStr(string.Empty);
                        return Lisp.ToStr(Clipboard.GetText());
                    }
                    catch (Exception ex)
                    {
                        if (attempt == 2)
                        {
                            FdclSession.Log("ui-clipboard 失败：" + ex.Message);
                            return Lisp.ToNil();
                        }
                        System.Threading.Thread.Sleep(30);
                    }
                }
                return Lisp.ToNil();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:ui-clipboard", ex);
        }
    }

        // ---------------- 供宿主/自检复用的内部实现 ----------------

        private static void CollectValueControls(FdclControl root, List<FdclControl> list)
        {
            if (root == null || list == null) return;
            if (!string.IsNullOrEmpty(root.Key) && root.Type != FdclControlType.Dialog
                && FdclFormHost.IsValueControlType(root.Type))
            {
                list.Add(root);
            }
            foreach (FdclControl child in root.Children) CollectValueControls(child, list);
        }

        private static List<KeyValuePair<string, string>> CollectSnapshotPairs(UiForm form, string[] only)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            if (form == null) return pairs;

            HashSet<string> filter = null;
            if (only != null)
            {
                filter = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string k in only)
                    if (!string.IsNullOrEmpty(k)) filter.Add(k);
                if (filter.Count == 0) filter = null;
            }

            if (form.Ipc != null && form.Ipc.IsAlive)
            {
                string keys = filter == null ? string.Empty : string.Join(IpcFieldSep.ToString(), only);
                string reply = FdclIpc.Request(form.Ipc, "snapshot", keys);
                if (reply == null) return pairs;
                foreach (string rec in reply.Split(new[] { IpcRecordSep }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int sep = rec.IndexOf(IpcFieldSep);
                    if (sep <= 0) continue;
                    pairs.Add(new KeyValuePair<string, string>(
                        FdclIpc.UnB64(rec.Substring(0, sep)),
                        FdclIpc.UnB64(rec.Substring(sep + 1))));
                }
                return pairs;
            }

            var controls = new List<FdclControl>();
            CollectValueControls(form.Dialog, controls);

            if (form.Host != null && form.Host.IsAlive)
            {
                foreach (FdclControl c in controls)
                {
                    if (filter != null && !filter.Contains(c.Key)) continue;
                    if (form.Host.Tile(c.Key) == null) continue;
                    form.Host.SyncValue(c.Key);
                    object raw = form.Host.ReadValue(c.Key);
                    if (raw == null) continue;
                    pairs.Add(new KeyValuePair<string, string>(c.Key, Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty));
                }
                return pairs;
            }

            foreach (FdclControl c in controls)
            {
                if (filter != null && !filter.Contains(c.Key)) continue;
                string v = c.GetText("Value");
                if (v == null) v = c.GetText("Text");
                pairs.Add(new KeyValuePair<string, string>(c.Key, v ?? string.Empty));
            }
            return pairs;
        }

        private static int ApplyPairs(UiForm form, List<KeyValuePair<string, string>> pairs)
        {
            if (form == null || pairs == null || pairs.Count == 0) return 0;

            int applied = 0;
            if (form.Ipc != null && form.Ipc.IsAlive)
            {
                var records = new List<string>();
                foreach (KeyValuePair<string, string> p in pairs)
                    records.Add(p.Key + IpcFieldSep + p.Value);
                string reply = FdclIpc.Request(form.Ipc, "restore", records.ToArray());
                if (reply == null) return 0;
                int.TryParse(reply, NumberStyles.Integer, CultureInfo.InvariantCulture, out applied);
            }
            else
            {
                foreach (KeyValuePair<string, string> p in pairs)
                    if (ApplyValue(form, p.Key, p.Value)) applied++;
            }

            // CAD 侧模型同步：之后保存/重开表单仍能拿到最新值
            foreach (KeyValuePair<string, string> p in pairs)
            {
                FdclControl c = FindControl(form, p.Key);
                if (c != null) c.Set("Value", p.Value);
            }
            return applied;
        }

        private static bool ApplyValue(UiForm form, string key, string value)
        {
            if (form == null || string.IsNullOrEmpty(key)) return false;
            value = value ?? string.Empty;
            if (form.Host != null && form.Host.IsAlive)
            {
                if (form.Host.Tile(key) == null) return false;
                form.Host.WriteValue(key, value);
                return true;
            }
            FdclControl c = FindControl(form, key);
            if (c == null) return false;
            c.Set("Value", value);
            return true;
        }

        private static bool ApplyBatchOp(UiForm form, string op, string key, string prop, string value)
        {
            if (form == null || string.IsNullOrEmpty(key)) return false;
            value = value ?? string.Empty;
            switch (op)
            {
                case "set":
                {
                    if (string.IsNullOrEmpty(prop)) return false;
                    if (form.Host != null && form.Host.IsAlive && form.Host.Tile(key) != null)
                    {
                        if (!form.Host.SetProperty(key, prop, value)) return false;
                        FdclControl c = FindControl(form, key);
                        if (c != null) c.Set(prop, value);
                        return true;
                    }
                    FdclControl model = FindControl(form, key);
                    if (model == null) return false;
                    model.Set(prop, value);
                    return true;
                }
                case "progress":
                {
                    double v;
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return false;
                    if (v < 0) v = 0;
                    if (v > 100) v = 100;
                    if (form.Host != null && form.Host.IsAlive)
                    {
                        var bar = form.Host.Tile(key) as ProgressBar;
                        if (bar == null) return false;
                        if (bar.Maximum < 100) bar.Maximum = 100;
                        bar.Value = v;
                        return true;
                    }
                    FdclControl model = FindControl(form, key);
                    if (model == null) return false;
                    model.Set("Value", v);
                    return true;
                }
                case "value":
                    return ApplyValue(form, key, value);
                default:
                    return false;
            }
        }

        private static void SyncModelFromOps(UiForm form, List<string[]> ops)
        {
            if (form == null || ops == null) return;
            foreach (string[] op in ops)
            {
                FdclControl c = FindControl(form, op[1]);
                if (c == null) continue;
                if (op[0] == "set" && op[2].Length > 0) c.Set(op[2], op[3]);
                else if (op[0] == "value" || op[0] == "progress") c.Set("Value", op[3]);
            }
        }

        private static List<KeyValuePair<string, string>> ReadPairRows(List<object> rows)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            if (rows == null) return pairs;
            foreach (object row in rows)
            {
                var cells = row as List<object>;
                if (cells == null || cells.Count == 0) continue;
                string key = TextOf(cells[0]);
                if (key.Length == 0) continue;
                string value = cells.Count > 1 ? TextOf(cells[1]) : string.Empty;
                pairs.Add(new KeyValuePair<string, string>(key, value));
            }
            return pairs;
        }

        private static string TextOf(object o)
        {
            if (o == null) return string.Empty;
            var s = o as string;
            if (s != null) return s;
            return Convert.ToString(o, CultureInfo.InvariantCulture) ?? string.Empty;
        }

        private static double RealOf(object o)
        {
            if (o is double) return (double)o;
            if (o is int) return (int)o;
            if (o is short) return (short)o;
            double d;
            string s = Convert.ToString(o, CultureInfo.InvariantCulture);
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0;
        }

        // ---------------- 状态目录 / 转义 / 几何 ----------------

        private static string StateDir
        {
            get
            {
                string dir = Path.Combine(Path.GetDirectoryName(FdclSession.LogPath), "ui-state");
                try { Directory.CreateDirectory(dir); } catch { }
                return dir;
            }
        }

        /// <summary>把「名称或路径」解析成落盘文件；纯名称落在 %AppData%\FreePress\ui-state\ 下。</summary>
        private static string ResolveStateFile(string nameOrPath, string suffix)
        {
            string arg = (nameOrPath ?? string.Empty).Trim();
            if (arg.Length == 0) arg = "default";
            bool looksLikePath = arg.IndexOf('\\') >= 0 || arg.IndexOf('/') >= 0 || arg.IndexOf(':') >= 0
                || arg.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)
                || arg.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                || arg.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase);
            if (!looksLikePath)
            {
                foreach (char bad in Path.GetInvalidFileNameChars()) arg = arg.Replace(bad, '_');
                return Path.Combine(StateDir, arg + suffix);
            }
            if (Path.IsPathRooted(arg)) return arg;
            string local = Path.Combine(StateDir, arg);
            string parent = Path.GetDirectoryName(local);
            if (!string.IsNullOrEmpty(parent))
            {
                try { Directory.CreateDirectory(parent); } catch { }
            }
            return local;
        }

        private static string ProfileName(UiForm form, string name)
        {
            string n = (name ?? string.Empty).Trim();
            if (n.Length == 0) n = form != null ? (form.Title ?? string.Empty) : string.Empty;
            if (n.Trim().Length == 0) n = "default";
            return n.Trim();
        }

        internal static string EscapeValue(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            var sb = new StringBuilder(s.Length + 8);
            foreach (char c in s)
            {
                if (c == '\\') sb.Append("\\\\");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else sb.Append(c);
            }
            return sb.ToString();
        }

        internal static string UnescapeValue(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
                char n = s[++i];
                if (n == 'n') sb.Append('\n');
                else if (n == 'r') sb.Append('\r');
                else if (n == '\\') sb.Append('\\');
                else { sb.Append('\\'); sb.Append(n); }
            }
            return sb.ToString();
        }

        /// <summary>把 (键 值) 列表写成 UTF-8 文本：每行 key=value，值里的换行/反斜杠做转义。</summary>
        internal static bool SavePairsFile(string path, IList<KeyValuePair<string, string>> pairs, out string error)
        {
            error = null;
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# fdcl:ui values v1");
                if (pairs != null)
                {
                    foreach (KeyValuePair<string, string> p in pairs)
                        sb.AppendLine(EscapeValue(p.Key) + "=" + EscapeValue(p.Value));
                }
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        internal static bool LoadPairsFile(string path, out List<KeyValuePair<string, string>> pairs, out string error)
        {
            pairs = new List<KeyValuePair<string, string>>();
            error = null;
            try
            {
                if (!File.Exists(path)) { error = "文件不存在"; return false; }
                foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = raw.TrimEnd('\r');
                    string trimmed = line.Trim();
                    if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal)) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    pairs.Add(new KeyValuePair<string, string>(
                        UnescapeValue(line.Substring(0, eq)),
                        UnescapeValue(line.Substring(eq + 1))));
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static string GetBounds(UiForm form)
        {
            if (form == null) return null;
            if (form.Ipc != null && form.Ipc.IsAlive)
            {
                string reply = FdclIpc.Request(form.Ipc, "bounds", "get");
                return string.IsNullOrEmpty(reply) ? null : reply;
            }
            return FormatBounds(form.Host != null ? form.Host.Window : null);
        }

        internal static string FormatBounds(Window window)
        {
            if (window == null) return null;
            int state = (int)window.WindowState;
            Rect bounds = window.WindowState == WindowState.Normal
                ? new Rect(window.Left, window.Top, window.Width, window.Height)
                : window.RestoreBounds;
            if (bounds.IsEmpty || double.IsNaN(bounds.Width) || double.IsNaN(bounds.Height)
                || bounds.Width <= 0 || bounds.Height <= 0) return null;
            return string.Format(CultureInfo.InvariantCulture, "{0:0.##},{1:0.##},{2:0.##},{3:0.##},{4}",
                bounds.Left, bounds.Top, bounds.Width, bounds.Height, state);
        }

        internal static bool TryParseBounds(string text, out double left, out double top,
            out double width, out double height, out int state)
        {
            left = top = width = height = 0;
            state = 0;
            if (string.IsNullOrEmpty(text)) return false;
            string[] parts = text.Trim().Split(',');
            if (parts.Length < 4) return false;
            if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out left)) return false;
            if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out top)) return false;
            if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out width)) return false;
            if (!double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out height)) return false;
            if (parts.Length > 4) int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out state);
            if (double.IsNaN(left) || double.IsNaN(top) || double.IsNaN(width) || double.IsNaN(height)) return false;
            if (double.IsInfinity(left) || double.IsInfinity(top) || double.IsInfinity(width) || double.IsInfinity(height)) return false;
            return width > 0 && height > 0;
        }

        /// <summary>把位置/尺寸夹到当前虚拟屏幕范围内（显示器拔掉后窗口不至于跑到看不见的地方）。</summary>
        internal static void ClampToVirtualScreen(ref double left, ref double top, ref double width, ref double height)
        {
            double vl = SystemParameters.VirtualScreenLeft;
            double vt = SystemParameters.VirtualScreenTop;
            double vw = SystemParameters.VirtualScreenWidth;
            double vh = SystemParameters.VirtualScreenHeight;
            if (vw <= 0 || vh <= 0) return;
            if (width > vw) width = vw;
            if (height > vh) height = vh;
            if (width < 120) width = 120;
            if (height < 60) height = 60;
            if (left + width < vl + 80) left = vl + 80;
            if (left > vl + vw - 80) left = vl + vw - 80;
            if (top < vt) top = vt;
            if (top > vt + vh - 60) top = vt + vh - 60;
        }

        internal static void ApplyWindowBounds(Window window, double left, double top, double width, double height, int state)
        {
            if (window == null) return;
            ClampToVirtualScreen(ref left, ref top, ref width, ref height);
            if (window.SizeToContent != SizeToContent.Manual) window.SizeToContent = SizeToContent.Manual;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            if (window.WindowState != WindowState.Normal) window.WindowState = WindowState.Normal;
            window.Left = left;
            window.Top = top;
            window.Width = width;
            window.Height = height;
            if (state == (int)WindowState.Maximized) window.WindowState = WindowState.Maximized;
        }

        private static bool SetBounds(UiForm form, string bounds)
        {
            if (form == null || string.IsNullOrEmpty(bounds)) return false;
            double left, top, width, height;
            int state;
            if (!TryParseBounds(bounds, out left, out top, out width, out height, out state)) return false;

            if (form.Ipc != null && form.Ipc.IsAlive)
            {
                return FdclIpc.Request(form.Ipc, "bounds", "set",
                    left.ToString(CultureInfo.InvariantCulture),
                    top.ToString(CultureInfo.InvariantCulture),
                    width.ToString(CultureInfo.InvariantCulture),
                    height.ToString(CultureInfo.InvariantCulture),
                    state.ToString(CultureInfo.InvariantCulture)) != null;
            }

            Window w = form.Host != null ? form.Host.Window : null;
            if (w == null) return false;
            ApplyWindowBounds(w, left, top, width, height, state);
            return true;
        }

        /// <summary>自检/测试用：按与左通道一致的口径从已构建的 FdclFormHost 采快照。</summary>
        internal static List<KeyValuePair<string, string>> SnapshotHost(FdclFormHost host)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            if (host == null) return pairs;
            var controls = new List<FdclControl>();
            CollectValueControls(host.Dialog, controls);
            foreach (FdclControl c in controls)
            {
                if (host.Tile(c.Key) == null) continue;
                host.SyncValue(c.Key);
                object raw = host.ReadValue(c.Key);
                if (raw == null) continue;
                pairs.Add(new KeyValuePair<string, string>(c.Key,
                    Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty));
            }
            return pairs;
        }

        /// <summary>自检/测试用：把值列表写回已构建的 FdclFormHost，返回生效个数。</summary>
        internal static int RestoreHost(FdclFormHost host, IEnumerable<KeyValuePair<string, string>> pairs)
        {
            if (host == null || pairs == null) return 0;
            int applied = 0;
            foreach (KeyValuePair<string, string> p in pairs)
            {
                if (host.Tile(p.Key) == null) continue;
                host.WriteValue(p.Key, p.Value);
                applied++;
            }
            return applied;
        }

        internal static void SplitInitialPath(string initial, out string dir, out string file)
        {
            dir = string.Empty;
            file = string.Empty;
            if (string.IsNullOrEmpty(initial)) return;
            try
            {
                string s = initial.Trim();
                if (Directory.Exists(s)) { dir = s; return; }
                if (File.Exists(s)) { dir = Path.GetDirectoryName(s) ?? string.Empty; file = Path.GetFileName(s); return; }
                // 路径还不存在时按字面拆开（用户可能给了“目录\默认名.txt”）
                file = Path.GetFileName(s);
                dir = Path.GetDirectoryName(s) ?? string.Empty;
            }
            catch { }
        }

        private static string PickFileInProcess(string mode, string title, string filter, string initial)
        {
            string dir, file;
            SplitInitialPath(initial, out dir, out file);
            try
            {
                if (mode == "folder")
                {
                    using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
                    {
                        dlg.Description = string.IsNullOrEmpty(title) ? "选择文件夹" : title;
                        dlg.ShowNewFolderButton = true;
                        if (!string.IsNullOrEmpty(dir)) dlg.SelectedPath = dir;
                        return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dlg.SelectedPath : null;
                    }
                }
                if (mode == "save")
                {
                    var dlg = new Microsoft.Win32.SaveFileDialog
                    {
                        Title = string.IsNullOrEmpty(title) ? "保存" : title,
                        Filter = string.IsNullOrEmpty(filter) ? "所有文件|*.*" : filter,
                        InitialDirectory = dir ?? string.Empty,
                        FileName = file ?? string.Empty,
                        OverwritePrompt = true
                    };
                    return dlg.ShowDialog() == true ? dlg.FileName : null;
                }
                var open = new Microsoft.Win32.OpenFileDialog
                {
                    Title = string.IsNullOrEmpty(title) ? "打开" : title,
                    Filter = string.IsNullOrEmpty(filter) ? "所有文件|*.*" : filter,
                    InitialDirectory = dir ?? string.Empty,
                    FileName = file ?? string.Empty,
                    CheckFileExists = true,
                    Multiselect = false
                };
                return open.ShowDialog() == true ? open.FileName : null;
            }
            catch (Exception ex)
            {
                FdclSession.Log("ui-file 失败：" + ex.Message);
                return null;
            }
        }
    }
}
