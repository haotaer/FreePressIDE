using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// .odcl 数据流（akz 容器里的 CArchive 段）读取器 —— 本项目独立实现。
    ///
    /// 结构依据：公开帮助文档给出的工程层次 + tools\samples 真实样本逐字节比对，
    /// 多份样本交叉验证字段顺序与宽度，不依赖任何第三方源码。
    ///
    /// 一个工程文件自上而下分四段，每段自带一个小版本号，段内字段随版本增减：
    ///   ① 工程段：版本、口令标志、LISP 文件名、工程名、表单个数、CAD 版本
    ///   ② 表单段：表单号、名字、父表单、页签序、UUID、控件个数
    ///   ③ 控件段：控件号、图形列表、ActiveX 标志、属性个数
    ///   ④ 属性段：属性号、类型、标志、隐藏位、按类型取的值
    /// 表单段之后还可能跟一段图片表，单独由 OdclPictures 读取。
    ///
    /// 字符串在流里的常规写法：0xFF + 0xFFFE + 长度 + UTF-16LE；长度本身可跨 1/3/5 字节。
    /// </summary>
    internal static class OdclArchiveReader
    {
        /// <summary>表单或控件在内存里的展开形态。</summary>
        public sealed class Node
        {
            public string Name = string.Empty;
            public string Title = string.Empty;      // 表单标题 / 控件文字
            public int TypeId = -1;                  // 控件类型号
            public double Left, Top, Width, Height;
            public bool HasBounds;
            public string Text = string.Empty;       // Text/Value 属性的内容（编辑框等）
            public bool HasBackColor;                // 文件里显式写了底色
            public bool HasForeColor;                // 文件里显式写了字色
            public uint BackColor;                   // 0x00BBGGRR
            public uint ForeColor;
            /// <summary>属性 135 标题栏图标：指向工程图片表的图片号，-1 = 没设。</summary>
            public int IconId = -1;
            public readonly List<string> Items = new List<string>();
            public readonly Dictionary<int, object> Props = new Dictionary<int, object>();
            public readonly List<Node> Children = new List<Node>();

            public string PropText(int id)
            {
                object v;
                return Props.TryGetValue(id, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
            }

            public double? PropNumber(int id)
            {
                object v;
                if (!Props.TryGetValue(id, out v) || v == null) return null;
                double d;
                if (v is double) return (double)v;
                if (v is int) return (int)v;
                if (double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
                return null;
            }
        }

        /// <summary>一个工程文件的完整读取结果。</summary>
        public sealed class Project
        {
            public string Key = string.Empty;
            public string LispFileName = string.Empty;
            public int Version;
            public int AutoCadVersion;
            public int PictureCount;
            public readonly List<Node> Forms = new List<Node>();
            /// <summary>工程图片表，按图片号索引。</summary>
            public readonly Dictionary<int, OdclPictures.Picture> Pictures = new Dictionary<int, OdclPictures.Picture>();
            public readonly List<string> PictureWarnings = new List<string>();
        }

        // ---- 属性号（编号来自样本比对）----
        public const int PName = 1, PCaption = 6, PEnabled = 10, PHeight = 18, PLeft = 21, PList = 22,
            PText = 33, PTitleBarText = 35, PTop = 37, PValue = 38, PVisible = 39, PWidth = 40, PTabsCaption = 30,
            PFontColor = 112, PBackgroundColor = 127, PForegroundColor = 186, PAlternatingColor = 233,
            PTitleBarIcon = 135;

        // ---------------- 对外入口 ----------------

        public static bool TryRead(string path, out Project project, out string why)
        {
            project = null;
            why = null;
            byte[] payload;
            if (!OdclBinary.TryDecodePayload(File.ReadAllBytes(path), out payload, out why)) return false;
            return TryReadPayload(payload, out project, out why);
        }

        /// <summary>
        /// 从完整文件字节解析（可以带 akz 外壳，也可以是 dcl-Project-Export 输出的裸数据流）。
        /// 内嵌 LISP 的 base64 工程数据走这一条。
        /// </summary>
        public static bool TryReadBytes(byte[] fileBytes, out Project project, out string why, out string kind)
        {
            project = null;
            why = null;
            kind = null;
            if (fileBytes == null || fileBytes.Length < 4)
            {
                why = "数据为空";
                return false;
            }
            if (OdclBinary.IsOdclContainer(fileBytes))
            {
                kind = "akz";
                byte[] payload;
                if (!OdclBinary.TryDecodePayload(fileBytes, out payload, out why)) return false;
                return TryReadPayload(payload, out project, out why);
            }
            kind = "carchive";
            return TryReadPayload(fileBytes, out project, out why);
        }

        public static bool TryReadPayload(byte[] payload, out Project project, out string why)
        {
            project = null;
            why = null;
            Trace.Clear();
            Tracing = true;
            try
            {
                var parser = new StreamParser(payload, reason =>
                {
                    throw new InvalidDataException("版本/结构不符：" + reason);
                });
                project = parser.Run();
                why = "解析成功：表单 " + project.Forms.Count + " 个";
                return true;
            }
            catch (Exception ex)
            {
                project = null;
                why = ex.Message;
                return false;
            }
            finally
            {
                Tracing = false;
            }
        }

        // ---------------- 段解析流水线 ----------------

        /// <summary>
        /// 按 工程段 → 表单段（含控件段、属性段）→ 图片表 的顺序推进游标。
        /// 任何结构异常都通过 halt 抛给上层，由 TryReadPayload 统一转成 why。
        /// </summary>
        private sealed class StreamParser
        {
            private readonly ByteCursor _cur;
            private readonly Action<string> _halt;
            private readonly Project _proj = new Project();

            internal StreamParser(byte[] payload, Action<string> halt)
            {
                _cur = new ByteCursor(payload);
                _halt = halt;
            }

            internal Project Run()
            {
                ReadHead();
                for (uint i = 0; i < _formCount; i++) _proj.Forms.Add(ReadForm());
                ReadPictures();
                return _proj;
            }

            private uint _formCount;

            /// <summary>① 工程段。</summary>
            private void ReadHead()
            {
                int version = _cur.Byte();
                _proj.Version = version;
                if (version <= 14) _cur.Drop(3);
                if (version < 12) _cur.Bit32();          // 旧版另有「是否加密」标志
                _cur.Text();                              // 口令（本项目不处理加密工程）
                _proj.LispFileName = _cur.Text();
                _proj.Key = _cur.Text();
                if (version < 12 && version >= 6) _cur.Text();   // 旧版的分发文件名
                _formCount = _cur.DWord();
                _proj.AutoCadVersion = _cur.Int();
            }

            /// <summary>② 表单段。</summary>
            private Node ReadForm()
            {
                var form = new Node();
                int version = _cur.Byte();
                if (version <= 7) _cur.Drop(3);
                form.TypeId = _cur.Int();
                if (version < 9) _cur.Text();             // 旧版另有表单名
                form.Name = _cur.Text();
                _cur.Text();                              // 父表单名
                _cur.Short();                             // 页签序号
                _cur.Text();                              // UUID
                if (version >= 4 && version <= 6) _cur.Drop(1);

                int count = _cur.Word();
                for (int i = 0; i < count; i++) form.Children.Add(ReadControl());
                return form;
            }

            /// <summary>③ 控件段。</summary>
            private Node ReadControl()
            {
                var node = new Node();
                int version = _cur.Byte();
                if (version <= 10) _cur.Drop(3);
                if (version < 12) _cur.Text();            // 旧版 ActiveX 类型名
                node.TypeId = _cur.Int();
                if (version < 9) _cur.Drop(2);            // 旧版客户区高度
                if (version < 8) _cur.Int();              // 旧版购买状态
                if (version >= 6) _cur.Int();             // 控件号
                if (version >= 5)
                {
                    bool hasImageList = version <= 10 ? _cur.Bit32() : _cur.Bit();
                    if (hasImageList)
                    {
                        _cur.Int();                       // 图形列表版本
                        bool empty = _cur.Bit();
                        if (!empty) _halt("图像列表非空，暂不支持跳过 MFC CImageList 数据（控件 " + node.TypeId + "）");
                    }
                }
                if (_cur.Bit()) _halt("ActiveX 初始化数据，暂不支持（控件 " + node.TypeId + "）");

                int propCount = _cur.Word();
                for (int i = 0; i < propCount; i++) AddProperty(node);
                return node;
            }

            /// <summary>④ 属性段。</summary>
            private void AddProperty(Node node)
            {
                int version = _cur.Byte();
                if (version <= 7) _cur.Drop(3);
                int id = version <= 5 ? _cur.Int() : _cur.Short();
                int type = _cur.Int();
                uint flags = version >= 7 ? _cur.DWord() : 0;
                bool hidden = _cur.Bit();

                object value = ValueOf(type, version, node);
                node.Props[id] = value;
                Flatten(node, id, value);

                _ = flags;
                _ = hidden;
            }

            /// <summary>
            /// 按属性类型取值。类型号分三族：
            /// 单值（1/2/3/4/5/6/7/8/9/10）、序列（11/12）、矩阵（19/20），外加 ActiveX 描述符（18）与保留号。
            /// </summary>
            private object ValueOf(int type, int version, Node node)
            {
                switch (type)
                {
                    // 单值族
                    case 1:   // 整数
                    case 5:   // 枚举
                    case 7:   // 图片（存的是图片号）
                        return _cur.Int();
                    case 2:   // 字符串
                    case 6:   // 事件名
                        return _cur.Text();
                    case 3:   // 浮点
                        return _cur.Real();
                    case 4:   // 布尔
                        return _cur.Bit32();
                    case 8:   // 自定义：无数据
                        return null;
                    case 9:   // 图形列表序号
                        return _cur.Short();
                    case 10:  // 颜色
                        return _cur.DWord();

                    // 序列族
                    case 11: return TextSequence();
                    case 12: return IntSequence();

                    // 矩阵族：只跳过，不保留内容
                    case 19:
                    case 20:
                        SkipMatrix(type);
                        return null;

                    // ActiveX
                    case 18:
                        SkipAxDescriptor(version);
                        return null;
                    case 13:
                    case 14:
                    case 15:
                    case 16:
                    case 17:
                        _halt("遇到 ActiveX 属性类型 " + type + "（控件 " + node.TypeId + "）");
                        return null;

                    default:
                        _halt("未知属性类型 " + type);
                        return null;
                }
            }

            private object TextSequence()
            {
                uint n = _cur.DWord();
                if (n > 100000) _halt("字符串数组长度异常");
                var list = new List<string>((int)n);
                for (uint i = 0; i < n; i++) list.Add(_cur.Text());
                return list;
            }

            private object IntSequence()
            {
                uint n = _cur.DWord();
                if (n > 100000) _halt("整型数组长度异常");
                var list = new List<int>((int)n);
                for (uint i = 0; i < n; i++) list.Add(_cur.Int());
                return list;
            }

            /// <summary>二维数组：行数 × 每行列数，内容不需要，逐格走过。</summary>
            private void SkipMatrix(int type)
            {
                uint rows = _cur.DWord();
                if (rows > 10000) _halt("二维数组长度异常");
                for (uint r = 0; r < rows; r++)
                {
                    uint cols = _cur.DWord();
                    if (cols > 10000) _halt("二维数组列数异常");
                    for (uint c = 0; c < cols; c++)
                    {
                        if (type == 19) _cur.Text(); else _cur.Int();
                    }
                }
            }

            /// <summary>ActiveX 描述符：5 个槽位 + 一张方法表，本实现只允许全空。</summary>
            private void SkipAxDescriptor(int propVersion)
            {
                int selfVersion = propVersion <= 7 ? 1 : _cur.Byte();
                for (int i = 0; i < 5; i++)
                {
                    bool set = selfVersion <= 1 ? _cur.Bit32() : _cur.Bit();
                    if (set) _halt("ActiveX 描述符非空（属性版本 " + propVersion + "）");
                }
                bool hasMethods = selfVersion <= 1 ? _cur.Bit32() : _cur.Bit();
                if (hasMethods)
                {
                    int n = _cur.Word();
                    if (n > 0) _halt("ActiveX 方法表非空（" + n + " 项）");
                }
            }

            /// <summary>属性段尾随的工程图片表；读失败只记警告，不影响已读出的表单。</summary>
            private void ReadPictures()
            {
                if (_proj.Version < 9) return;   // 旧版图片表结构不同，直接跳过
                int count;
                try
                {
                    count = (int)_cur.DWord();
                }
                catch (Exception ex)
                {
                    _proj.PictureWarnings.Add("图片表计数读取失败：" + ex.Message);
                    return;
                }
                if (count < 0 || count > 20000)
                {
                    _proj.PictureWarnings.Add("图片表数量异常：" + count + "，已跳过");
                    return;
                }
                _proj.PictureCount = count;

                int pos = _cur.Offset;
                for (int i = 0; i < count; i++)
                {
                    string why;
                    OdclPictures.Picture pic;
                    try
                    {
                        pic = OdclPictures.ReadOne(_cur.Raw, ref pos, out why);
                    }
                    catch (Exception ex)
                    {
                        _proj.PictureWarnings.Add("图片 " + i + " 解析异常：" + ex.Message);
                        return;
                    }
                    if (pic == null)
                    {
                        if (!string.IsNullOrEmpty(why)) _proj.PictureWarnings.Add(why);
                        break;
                    }
                    if (pic.Id >= 0) _proj.Pictures[pic.Id] = pic;
                    if (!string.IsNullOrEmpty(pic.Error))
                        _proj.PictureWarnings.Add("图片 " + pic.Id + "（" + OdclPictures.TypeName(pic.Type) + "）：" + pic.Error);
                    if (!string.IsNullOrEmpty(why))
                    {
                        _proj.PictureWarnings.Add(why);
                        break;
                    }
                }
                _cur.Offset = pos;
            }
        }

        /// <summary>把常用属性摊平到 Node 的直读字段上，渲染层不必再查 Props。</summary>
        private static void Flatten(Node node, int id, object value)
        {
            switch (id)
            {
                case PName:
                    node.Name = value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
                    break;
                case PCaption:
                    node.Title = value as string ?? string.Empty;
                    break;
                case PTitleBarText:
                    if (string.IsNullOrEmpty(node.Title)) node.Title = value as string ?? string.Empty;
                    break;
                case PTitleBarIcon:
                {
                    int iconId = -1;
                    if (value is int) iconId = (int)value;
                    else int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out iconId);
                    node.IconId = iconId;
                    break;
                }
                case PLeft: AssignNumber(value, ref node.Left); break;
                case PTop: AssignNumber(value, ref node.Top); break;
                case PWidth: AssignNumber(value, ref node.Width); break;
                case PHeight: AssignNumber(value, ref node.Height); break;
                case PText:
                {
                    string text = value as string ?? string.Empty;
                    node.Text = text;
                    if (string.IsNullOrEmpty(node.Title)) node.Title = text;
                    break;
                }
                case PValue:
                    if (string.IsNullOrEmpty(node.Text)) node.Text = value as string ?? string.Empty;
                    break;
                case PBackgroundColor:
                    if (value is uint && IsExplicitColor((uint)value))
                    {
                        node.HasBackColor = true;
                        node.BackColor = (uint)value;
                    }
                    break;
                case PForegroundColor:
                case PFontColor:
                    if (value is uint && IsExplicitColor((uint)value) && !node.HasForeColor)
                    {
                        node.HasForeColor = true;
                        node.ForeColor = (uint)value;
                    }
                    break;
                case PList:
                    CollectItems(node, value);
                    break;
            }

            // 只要出现四个位置属性中的任意一个，就认为这份文件给了真实坐标
            if (id == PLeft || id == PTop || id == PWidth || id == PHeight) node.HasBounds = true;
        }

        /// <summary>列表内容：可能是字符串数组，也可能是 "\n" 分隔的整串。</summary>
        private static void CollectItems(Node node, object value)
        {
            var parts = value as List<string>;
            if (parts != null)
            {
                node.Items.Clear();
                foreach (string entry in parts) SplitLines(node.Items, entry);
                return;
            }
            string raw = value as string;
            if (raw != null) SplitLines(node.Items, raw);
        }

        private static void SplitLines(List<string> sink, string text)
        {
            foreach (string part in text.Split('\n'))
            {
                if (part.Length > 0) sink.Add(part);
            }
        }

        private static void AssignNumber(object value, ref double target)
        {
            if (value is int) { target = (int)value; return; }
            if (value is double) { target = (double)value; return; }
            string text = value as string;
            double parsed;
            if (text != null && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)) target = parsed;
        }

        // ---------------- 转 Fdcl 文档 ----------------

        /// <summary>把解析结果转成 Fdcl 文档（真实坐标 + 标题/文字/列表）。</summary>
        public static FdclDocument ToDocument(Project project, string path)
        {
            var doc = new FdclDocument { SourcePath = path };
            if (project == null) return doc;
            foreach (Node form in project.Forms)
            {
                Node formNode = form;
                foreach (Node c in form.Children)
                {
                    if (c.TypeId == 1) { formNode = c; break; }
                }

                var dialog = new FdclControl(FdclControlType.Dialog)
                {
                    Name = string.IsNullOrEmpty(formNode.Name) ? "Form" : formNode.Name,
                    Key = string.IsNullOrEmpty(formNode.Name) ? "Form" : formNode.Name
                };
                dialog.Set("Title", formNode.Title);
                dialog.Set("Width", formNode.Width > 0 ? formNode.Width : 400.0);
                dialog.Set("Height", formNode.Height > 0 ? formNode.Height : 300.0);
                dialog.Set("Left", 0.0);
                dialog.Set("Top", 0.0);
                CopyEventProps(formNode, dialog);

                // 属性 135 的值是工程图片表里的图片号：解出位图落成 PNG，
                // 由 FdclFormHost 设到 Window.Icon。没有对应的 dcl-Form-SetIcon，图标只来自这里。
                if (formNode.IconId >= 0)
                {
                    dialog.Set("IconId", formNode.IconId);
                    OdclPictures.Picture pic;
                    if (project.Pictures.TryGetValue(formNode.IconId, out pic) && pic.Usable)
                    {
                        string iconPath = CacheIconPng(path, project.Key, pic);
                        if (!string.IsNullOrEmpty(iconPath)) dialog.Set("IconFile", iconPath);
                    }
                }

                foreach (Node child in form.Children)
                {
                    if (ReferenceEquals(child, formNode) || child.TypeId == 1) continue;
                    dialog.AddChild(BuildControl(child));
                }
                doc.Dialogs.Add(dialog);
            }
            return doc;
        }

        /// <summary>把图标 PNG 落到临时目录，返回文件路径（供 Window.Icon 用）。</summary>
        private static string CacheIconPng(string sourcePath, string projectKey, OdclPictures.Picture pic)
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "fdcl_icons");
                Directory.CreateDirectory(dir);
                string name = (string.IsNullOrEmpty(projectKey) ? "proj" : projectKey)
                    + "_odcl" + pic.Id.ToString(CultureInfo.InvariantCulture) + ".png";
                foreach (char bad in Path.GetInvalidFileNameChars())
                    name = name.Replace(bad, '_');
                string full = Path.Combine(dir, name);
                File.WriteAllBytes(full, pic.Png);
                return full;
            }
            catch
            {
                return null;
            }
        }

        private static FdclControl BuildControl(Node node)
        {
            var control = new FdclControl(ControlKind(node.TypeId))
            {
                Name = node.Name,
                Key = node.Name
            };
            control.Set("Left", node.Left);
            control.Set("Top", node.Top);
            control.Set("Width", node.Width);
            control.Set("Height", node.Height);
            // ODCL type 34 是分隔条（Splitter），type 17 才是普通 Separator。
            // 两者在 FdclControlType 里共用一个枚举，这里用扩展属性区分，渲染层据此建 GridSplitter。
            if (node.TypeId == 34) control.Set("Splitter", true);
            if (!string.IsNullOrEmpty(node.Title)) control.Set("Label", node.Title);
            if (!string.IsNullOrEmpty(node.Text))
            {
                control.Set("Value", node.Text);
                if (string.IsNullOrEmpty(node.Title)) control.Set("Label", node.Text);
            }
            if (node.Items.Count > 0) control.Set("Items", new List<string>(node.Items));

            // 文件里显式写了颜色就照写，没写则交给主题
            if (node.HasBackColor) control.Set("Background", ColorHex(node.BackColor));
            if (node.HasForeColor) control.Set("Foreground", ColorHex(node.ForeColor));

            object enabled;
            if (node.Props.TryGetValue(PEnabled, out enabled) && enabled is int) control.Set("Enabled", (int)enabled != 0);
            object visible;
            if (node.Props.TryGetValue(PVisible, out visible) && visible is int) control.Set("Visible", (int)visible != 0);
            CopyEventProps(node, control);
            return control;
        }

        /// <summary>
        /// 把事件属性（PropEvent 的 "c:项目/表单/控件#OnXxx"）保留到模型上，
        /// 渲染层才能判断某个控件到底配置了哪些事件，避免给没配置的控件挂一堆高频回调。
        /// </summary>
        private static void CopyEventProps(Node node, FdclControl control)
        {
            if (node == null || control == null) return;
            foreach (KeyValuePair<int, object> pair in node.Props)
            {
                string text = pair.Value as string;
                if (string.IsNullOrEmpty(text)) continue;
                int hash = text.LastIndexOf('#');
                if (hash < 0 || hash + 1 >= text.Length) continue;
                string eventName = text.Substring(hash + 1).Trim();
                if (eventName.Length > 2
                    && (eventName[0] == 'O' || eventName[0] == 'o')
                    && (eventName[1] == 'n' || eventName[1] == 'N'))
                {
                    control.Set("Event" + eventName, text);
                }
            }
        }

        /// <summary>0xFFFFFFFF（-1）与高位系统色索引都表示"用默认色"，不算显式指定。</summary>
        private static bool IsExplicitColor(uint value)
        {
            return value < 0x80000000u;
        }

        /// <summary>COLORREF(0x00BBGGRR) → "#RRGGBB"。</summary>
        private static string ColorHex(uint colorRef)
        {
            int r = (int)(colorRef & 0xFF);
            int g = (int)((colorRef >> 8) & 0xFF);
            int b = (int)((colorRef >> 16) & 0xFF);
            return "#" + r.ToString("X2") + g.ToString("X2") + b.ToString("X2");
        }

        /// <summary>流里的控件类型号 → Fdcl 控件类型（编号来自样本比对）。</summary>
        private static FdclControlType ControlKind(int typeId)
        {
            switch (typeId)
            {
                case 1: return FdclControlType.Dialog;
                case 2: return FdclControlType.Label;
                case 3: return FdclControlType.Button;
                case 4: return FdclControlType.ImageButton;
                case 5: return FdclControlType.GroupBox;
                case 6: return FdclControlType.TextBox;
                case 7: return FdclControlType.CheckBox;
                case 8: return FdclControlType.RadioButton;
                case 9: return FdclControlType.ComboBox;
                case 10: return FdclControlType.ListBox;
                case 11: return FdclControlType.ScrollBar;
                case 12: return FdclControlType.Slider;
                case 13: return FdclControlType.Image;
                case 14: return FdclControlType.TabControl;
                case 15: return FdclControlType.Calendar;
                case 16: return FdclControlType.TreeView;
                case 17: return FdclControlType.Separator;
                case 18: return FdclControlType.ProgressBar;
                case 19: return FdclControlType.NumericBox;
                case 20: return FdclControlType.Hyperlink;
                case 21: return FdclControlType.Slider;
                case 22: return FdclControlType.Image;
                case 23: return FdclControlType.Image;
                case 24: return FdclControlType.WebBrowser;
                case 25: return FdclControlType.Image;
                case 26: return FdclControlType.ListView;
                case 27: return FdclControlType.ListBox;
                case 28: return FdclControlType.ListBox;
                case 29: return FdclControlType.Label;
                case 30: return FdclControlType.ListBox;
                case 31: return FdclControlType.Image;
                case 32: return FdclControlType.ComboBox;
                case 33: return FdclControlType.DataGrid;
                case 34: return FdclControlType.Separator;
                case 35: return FdclControlType.Image;
                case 36: return FdclControlType.FilePicker;
                default: return FdclControlType.Label;
            }
        }

        // ---------------- 字节游标 ----------------

        public static readonly List<string> Trace = new List<string>();
        public static bool Tracing;

        /// <summary>
        /// 一个只管"往前挪、按宽度取"的小端字节游标。
        /// 越界立即抛 InvalidDataException，上层据此判定结构不符。
        /// </summary>
        private sealed class ByteCursor
        {
            private readonly byte[] _data;
            private int _at;

            internal ByteCursor(byte[] data) { _data = data; }

            /// <summary>当前读位置；图片表读取需要就地前后跳。</summary>
            internal int Offset
            {
                get { return _at; }
                set { _at = value < 0 ? 0 : (value > _data.Length ? _data.Length : value); }
            }

            internal byte[] Raw { get { return _data; } }

            private void Note(string kind, string value)
            {
                if (!Tracing) return;
                if (Trace.Count > 4000) return;
                Trace.Add(_at.ToString(CultureInfo.InvariantCulture) + " " + kind + " " + value);
            }

            private void Require(int n)
            {
                if (_at + n > _data.Length)
                    throw new InvalidDataException("数据越界（偏移 " + _at + "，需要 " + n + " 字节）");
            }

            internal void Drop(int n) { Require(n); _at += n; }

            internal byte Byte()
            {
                Require(1);
                byte v = _data[_at++];
                Note("u8", v.ToString(CultureInfo.InvariantCulture));
                return v;
            }

            internal int Short()
            {
                Require(2);
                short v = BitConverter.ToInt16(_data, _at);
                _at += 2;
                Note("i16", v.ToString(CultureInfo.InvariantCulture));
                return v;
            }

            internal int Word()
            {
                Require(2);
                ushort v = BitConverter.ToUInt16(_data, _at);
                _at += 2;
                Note("u16", v.ToString(CultureInfo.InvariantCulture));
                return v;
            }

            internal int Int()
            {
                Require(4);
                int v = BitConverter.ToInt32(_data, _at);
                _at += 4;
                Note("i32", v.ToString(CultureInfo.InvariantCulture));
                return v;
            }

            internal uint DWord()
            {
                Require(4);
                uint v = BitConverter.ToUInt32(_data, _at);
                _at += 4;
                Note("u32", v.ToString(CultureInfo.InvariantCulture));
                return v;
            }

            internal double Real()
            {
                Require(8);
                double v = BitConverter.ToDouble(_data, _at);
                _at += 8;
                return v;
            }

            internal bool Bit() { return Byte() != 0; }

            internal bool Bit32() { return Int() != 0; }

            /// <summary>字符串：常规写法是 0xFF + 0xFFFE + 长度 + UTF-16LE。</summary>
            internal string Text()
            {
                Require(1);
                byte lead = _data[_at];
                if (lead != 0xFF)
                {
                    // 少数早期文件直接用一个字节当长度
                    _at++;
                    return Utf16(lead);
                }
                _at++;
                Require(2);
                ushort marker = BitConverter.ToUInt16(_data, _at);
                _at += 2;
                if (marker != 0xFFFE)
                {
                    // 不是 UTF-16：刚才那两字节就是 ANSI 串的字节数
                    int bytes = marker;
                    Require(bytes);
                    string ansi = Encoding.Default.GetString(_data, _at, bytes);
                    _at += bytes;
                    return ansi;
                }
                string s = Utf16(TextSize());
                Note("str", "\"" + s + "\"");
                return s;
            }

            /// <summary>长度本身是变长编码：1 字节，遇 0xFF 变 2 字节，再遇 0xFFFF 变 4 字节。</summary>
            private int TextSize()
            {
                int size = Byte();
                if (size != 0xFF) return size;
                size = Word();
                if (size != 0xFFFF) return size;
                return Int();
            }

            private string Utf16(int chars)
            {
                if (chars <= 0) return string.Empty;
                Require(chars * 2);
                string s = Encoding.Unicode.GetString(_data, _at, chars * 2);
                _at += chars * 2;
                return s;
            }
        }
    }
}
