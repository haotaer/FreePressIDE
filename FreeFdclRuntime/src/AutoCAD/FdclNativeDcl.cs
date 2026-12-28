using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
// 平台命名空间（Autodesk.AutoCAD / ZwSoft.ZwCAD / Gssoft.Gscad）由 PlatformUsings.cs 统一映射。

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// 「FDCL 兼容 CAD 原生 DCL」语义层：用 FDCL 的 WPF 渲染器，跑经典 DCL 的编程模型
    /// （load_dialog / new_dialog / start_dialog / done_dialog / action_tile / set_tile /
    /// get_tile / mode_tile / start_list / add_list / end_list / dimx_tile / dimy_tile /
    /// start_image / fill_image / vector_image / end_image），跨 AutoCAD / 中望 / 浩辰 观感一致。
    ///
    /// ★ 为什么用 fdcl: 前缀：原生 DCL 函数是 CAD LISP 引擎的内建 subr，AutoLISP 不允许
    ///   defun 覆盖（OpenDCL 另起 dcl-* 命名正是此因）。因此这里注册为 fdcl:load_dialog 等
    ///   LispFunction（与内建不冲突）；老脚本用 (fdcl:port_lsp "x.lsp") 批量加前缀即可。
    ///
    /// 状态机与原生一致：new_dialog 只建不显（此刻可 set/get/dim），start_dialog 模态阻塞，
    /// done_dialog N 关闭并把 N 作为 start_dialog 返回值；关闭后仍可 get_tile。
    /// </summary>
    internal static class FdclNativeDcl
    {
        // ---------------- 会话状态 ----------------

        private sealed class Loaded
        {
            public int Id;
            public string Key;
            public string Path;
            public FdclDocument Doc;
        }

        private sealed class DrawOp
        {
            public int Kind;                 // 1=矩形 2=线段 3=幻灯片占位
            public double X1, Y1, X2, Y2, W, H;
            public int Color;
        }

        private sealed class Active
        {
            public string Name;
            public int DclId;
            public FdclControl Model;
            public FdclFormHost Host;
            public int Status;
            public bool Done;
            public bool Shown;
            public bool Suppress;
            public readonly Dictionary<string, string> Actions =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public string DefaultAction;

            public string ListKey;
            public int ListOp = 3;
            public int ListIndex = -1;
            public int ListCount;

            public string ImageKey;
            public readonly List<DrawOp> Draw = new List<DrawOp>();
            public readonly Dictionary<string, int[]> ImageSize =
                new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
        }

        private static readonly Dictionary<int, Loaded> Files = new Dictionary<int, Loaded>();
        private static int _nextId = 1;
        private static Active _active;

        private static string Log(string message)
        {
            FdclSession.Log("[ndcl] " + message);
            return message;
        }

        // ==================================================================================
        //  生命周期
        // ==================================================================================

        [LispFunction("fdcl:load_dialog")]
        public static ResultBuffer LoadDialog(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:load_dialog", delegate
            {
                return Lisp.ToInt(DoLoad(Lisp.Text(args, 0)));
            }, Lisp.ToNil());
        }

        private static int DoLoad(string path)
        {
            if (string.IsNullOrEmpty(path)) { Log("load_dialog：未指定 DCL 文件"); return -1; }
            string full = FdclProjectLoader.ResolvePath(path) ?? path.Trim().Trim('"');
            if (!File.Exists(full)) { Log("load_dialog：文件不存在 " + full); return -1; }

            string text;
            try { text = FdclProjectLoader.ReadText(full); }
            catch (Exception ex) { Log("load_dialog：读取失败 " + ex.Message); return -1; }

            FdclDocument doc = FdclUiBuilder.FromDclText(text);
            if (doc == null || doc.Dialogs.Count == 0)
            {
                Log("load_dialog：解析不出任何 dialog 定义 " + full);
                return -1;
            }

            int id = _nextId++;
            Files[id] = new Loaded
            {
                Id = id,
                Key = Path.GetFileNameWithoutExtension(full),
                Path = full,
                Doc = doc
            };
            Log("load_dialog " + full + " → id=" + id + "，" + doc.Dialogs.Count + " 个对话框");
            return id;
        }

        [LispFunction("fdcl:unload_dialog")]
        public static ResultBuffer UnloadDialog(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:unload_dialog", delegate
            {
                int id = Lisp.Int(args, 0, -1);
                if (_active != null && _active.DclId == id) DisposeActive();
                Files.Remove(id);
                Log("unload_dialog id=" + id);
                return Lisp.ToNil();
            }, Lisp.ToNil());
        }

        [LispFunction("fdcl:new_dialog")]
        public static ResultBuffer NewDialog(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:new_dialog", delegate
            {
                bool ok = DoNew(Lisp.Text(args, 0), Lisp.Int(args, 1, -1), Lisp.Text(args, 2));
                return ok ? Lisp.ToT() : Lisp.ToNil();
            }, Lisp.ToNil());
        }

        private static bool DoNew(string name, int id, string defaultAction)
        {
            DisposeActive();   // 同时刻仅一个活动对话框

            Loaded ld;
            if (!Files.TryGetValue(id, out ld))
            {
                Log("new_dialog：无效的 dclId " + id);
                return false;
            }
            FdclControl model = ld.Doc.FindDialog(name);
            if (model == null)
            {
                Log("new_dialog：项目 " + ld.Key + " 里没有对话框 " + name);
                return false;
            }

            FdclFormHost host;
            string err;
            try
            {
                // UseCadOwner 保持默认 true：以 CAD 主窗口为 Owner，压在图面之上。
                host = FdclFormHost.BuildCore(ld.Key, "dcl", model, IntPtr.Zero, out err);
            }
            catch (Exception ex) { host = null; err = ex.Message; }

            if (host == null)
            {
                Log("new_dialog：构建失败 " + err);
                return false;
            }

            var active = new Active
            {
                Name = name,
                DclId = id,
                Model = model,
                Host = host,
                DefaultAction = defaultAction
            };
            _active = active;

            WireTileEvents(active);
            EnsureLayout(host);
            Log("new_dialog " + name + "（id=" + id + "）");
            return true;
        }

        [LispFunction("fdcl:start_dialog")]
        public static ResultBuffer StartDialog(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:start_dialog", delegate
            {
                Active a = _active;
                if (a == null || a.Host == null)
                {
                    Log("start_dialog：没有 new_dialog 打开的对话框");
                    return Lisp.ToInt(0);
                }

                a.Done = false;
                a.Status = 0;
                EnsureLayout(a.Host);
                a.Shown = true;
                try
                {
                    // 模态：在 CAD 主线程（STA）上开 WPF 嵌套消息循环，阻塞到窗口关闭。
                    a.Host.Window.ShowDialog();
                }
                catch (Exception ex) { Log("start_dialog 显示失败：" + ex.Message); }
                finally { a.Shown = false; }

                if (!a.Done) a.Status = 0;   // 点窗口 X → 视作取消（0）
                return Lisp.ToInt(a.Status);
            }, Lisp.ToInt(0));
        }

        [LispFunction("fdcl:done_dialog")]
        public static ResultBuffer DoneDialog(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:done_dialog", delegate
            {
                int status = Lisp.Int(args, 0, 0);
                Active a = _active;
                if (a != null)
                {
                    a.Status = status;
                    a.Done = true;
                    try { if (a.Host != null) a.Host.Close("done"); } catch { }
                }
                return Lisp.ToT();
            }, Lisp.ToNil());
        }

        [LispFunction("fdcl:term_dialog")]
        public static ResultBuffer TermDialog(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:term_dialog", delegate
            {
                DisposeActive();
                return Lisp.ToNil();
            }, Lisp.ToNil());
        }

        // ==================================================================================
        //  控件读写 / 模式
        // ==================================================================================

        [LispFunction("fdcl:action_tile")]
        public static ResultBuffer ActionTile(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:action_tile", delegate
            {
                string key = Lisp.Text(args, 0);
                Active a = _active;
                if (a == null || string.IsNullOrEmpty(key)) return Lisp.ToNil();
                a.Actions[key] = Lisp.Text(args, 1) ?? string.Empty;
                return Lisp.ToT();
            }, Lisp.ToNil());
        }

        [LispFunction("fdcl:set_tile")]
        public static ResultBuffer SetTile(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:set_tile", delegate
            {
                string key = Lisp.Text(args, 0);
                string value = Lisp.Text(args, 1) ?? string.Empty;
                Active a = _active;
                if (a != null && a.Host != null && !string.IsNullOrEmpty(key))
                {
                    bool prev = a.Suppress;
                    a.Suppress = true;
                    try { a.Host.WriteValue(key, value); }
                    finally { a.Suppress = prev; }
                }
                return Lisp.ToStr(value);
            }, Lisp.ToNil());
        }

        [LispFunction("fdcl:get_tile")]
        public static ResultBuffer GetTile(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:get_tile", delegate
            {
                string key = Lisp.Text(args, 0);
                Active a = _active;
                if (a == null || a.Host == null || string.IsNullOrEmpty(key))
                    return Lisp.ToStr(string.Empty);
                object v = a.Host.ReadValue(key);
                return Lisp.ToStr(v == null ? string.Empty : Convert.ToString(v, CultureInfo.InvariantCulture));
            }, Lisp.ToStr(string.Empty));
        }

        [LispFunction("fdcl:mode_tile")]
        public static ResultBuffer ModeTile(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:mode_tile", delegate
            {
                string key = Lisp.Text(args, 0);
                int mode = Lisp.Int(args, 1, 0);
                Active a = _active;
                if (a != null && a.Host != null && !string.IsNullOrEmpty(key))
                {
                    switch (mode)
                    {
                        case 0: a.Host.SetEnabled(key, true); break;   // 启用
                        case 1: a.Host.SetEnabled(key, false); break;  // 禁用
                        case 2: a.Host.SetFocus(key); break;           // 聚焦
                        case 3:                                        // 全选编辑框
                        {
                            var tb = a.Host.Tile(key) as TextBox;
                            if (tb != null) { a.Host.SetFocus(key); tb.SelectAll(); }
                            break;
                        }
                    }
                }
                return Lisp.ToNil();
            }, Lisp.ToNil());
        }

        // ==================================================================================
        //  列表（list_box / popup_list）
        // ==================================================================================

        [LispFunction("fdcl:start_list")]
        public static ResultBuffer StartList(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:start_list", delegate
            {
                Active a = _active;
                if (a == null) return Lisp.ToNil();
                a.ListKey = Lisp.Text(args, 0);
                a.ListOp = Lisp.Int(args, 1, 3);
                a.ListIndex = Lisp.Int(args, 2, -1);
                a.ListCount = 0;
                return Lisp.ToT();
            }, Lisp.ToNil());
        }

        [LispFunction("fdcl:add_list")]
        public static ResultBuffer AddList(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:add_list", delegate
            {
                string text = Lisp.Text(args, 0) ?? string.Empty;
                Active a = _active;
                if (a == null || a.Host == null || string.IsNullOrEmpty(a.ListKey))
                    return Lisp.ToStr(text);
                var items = a.Host.Tile(a.ListKey) as ItemsControl;
                if (items == null) return Lisp.ToStr(text);

                bool prev = a.Suppress;
                a.Suppress = true;
                try
                {
                    switch (a.ListOp)
                    {
                        case 1:   // 修改指定项
                        {
                            int target = (a.ListIndex >= 0 ? a.ListIndex : 0) + a.ListCount;
                            if (target >= 0 && target < items.Items.Count) items.Items[target] = text;
                            else items.Items.Add(text);
                            break;
                        }
                        case 2:   // 追加
                            items.Items.Add(text);
                            break;
                        default:  // 3 = 清空后追加
                            if (a.ListCount == 0) items.Items.Clear();
                            items.Items.Add(text);
                            break;
                    }
                }
                finally { a.Suppress = prev; }
                a.ListCount++;
                return Lisp.ToStr(text);
            }, Lisp.ToNil());
        }

        [LispFunction("fdcl:end_list")]
        public static ResultBuffer EndList(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:end_list", delegate
            {
                Active a = _active;
                if (a != null) { a.ListKey = null; a.ListOp = 3; a.ListIndex = -1; a.ListCount = 0; }
                return Lisp.ToNil();
            }, Lisp.ToNil());
        }

        // ==================================================================================
        //  尺寸
        // ==================================================================================

        [LispFunction("fdcl:dimx_tile")]
        public static ResultBuffer DimXTile(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:dimx_tile", delegate
            {
                return Lisp.ToInt(Dim(_active, Lisp.Text(args, 0), true));
            }, Lisp.ToInt(0));
        }

        [LispFunction("fdcl:dimy_tile")]
        public static ResultBuffer DimYTile(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:dimy_tile", delegate
            {
                return Lisp.ToInt(Dim(_active, Lisp.Text(args, 0), false));
            }, Lisp.ToInt(0));
        }

        private static int Dim(Active a, string key, bool horizontal)
        {
            if (a == null || a.Host == null || string.IsNullOrEmpty(key)) return 0;

            // 优先用模型里的 DCL 尺寸属性（字符数），换算成像素。
            FdclControl c = FindControl(a.Model, key);
            int units = c != null ? ParseInt(c.GetText(horizontal ? "width" : "height")) : 0;
            if (units > 0) return units * 8;

            FrameworkElement el = a.Host.Tile(key);
            if (el != null)
            {
                double size = horizontal ? el.ActualWidth : el.ActualHeight;
                if (size > 0) return (int)Math.Round(size);
            }
            return horizontal ? 100 : 20;
        }

        // ==================================================================================
        //  图像绘制
        // ==================================================================================

        [LispFunction("fdcl:start_image")]
        public static ResultBuffer StartImage(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:start_image", delegate
            {
                Active a = _active;
                string key = Lisp.Text(args, 0);
                if (a == null || a.Host == null || string.IsNullOrEmpty(key)) return Lisp.ToNil();
                a.ImageKey = key;
                a.Draw.Clear();
                a.ImageSize[key] = new[] { Dim(a, key, true), Dim(a, key, false) };
                return Lisp.ToNil();
            }, Lisp.ToNil());
        }

        [LispFunction("fdcl:fill_image")]
        public static ResultBuffer FillImage(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:fill_image", delegate
            {
                Active a = _active;
                if (a != null && !string.IsNullOrEmpty(a.ImageKey))
                {
                    a.Draw.Add(new DrawOp
                    {
                        Kind = 1,
                        X1 = Lisp.Real(args, 0, 0),
                        Y1 = Lisp.Real(args, 1, 0),
                        W = Lisp.Real(args, 2, 0),
                        H = Lisp.Real(args, 3, 0),
                        Color = Lisp.Int(args, 4, 7)
                    });
                }
                return Lisp.ToNil();
            }, Lisp.ToNil());
        }

        [LispFunction("fdcl:vector_image")]
        public static ResultBuffer VectorImage(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:vector_image", delegate
            {
                Active a = _active;
                if (a != null && !string.IsNullOrEmpty(a.ImageKey))
                {
                    a.Draw.Add(new DrawOp
                    {
                        Kind = 2,
                        X1 = Lisp.Real(args, 0, 0),
                        Y1 = Lisp.Real(args, 1, 0),
                        X2 = Lisp.Real(args, 2, 0),
                        Y2 = Lisp.Real(args, 3, 0),
                        Color = Lisp.Int(args, 4, 7)
                    });
                }
                return Lisp.ToNil();
            }, Lisp.ToNil());
        }

        [LispFunction("fdcl:slide_image")]
        public static ResultBuffer SlideImage(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:slide_image", delegate
            {
                Active a = _active;
                if (a != null && !string.IsNullOrEmpty(a.ImageKey))
                {
                    a.Draw.Add(new DrawOp
                    {
                        Kind = 3,
                        X1 = Lisp.Real(args, 0, 0),
                        Y1 = Lisp.Real(args, 1, 0),
                        W = Lisp.Real(args, 2, 0),
                        H = Lisp.Real(args, 3, 0),
                        Color = 7
                    });
                }
                return Lisp.ToNil();
            }, Lisp.ToNil());
        }

        [LispFunction("fdcl:draw_slide")]
        public static ResultBuffer DrawSlide(ResultBuffer args)
        {
            return SlideImage(args);   // draw_slide 与 slide_image 同义
        }

        [LispFunction("fdcl:end_image")]
        public static ResultBuffer EndImage(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:end_image", delegate
            {
                Active a = _active;
                if (a == null || a.Host == null || string.IsNullOrEmpty(a.ImageKey))
                    return Lisp.ToNil();
                try { RenderImage(a); }
                catch (Exception ex) { Log("end_image 渲染失败：" + ex.Message); }
                a.ImageKey = null;
                a.Draw.Clear();
                return Lisp.ToNil();
            }, Lisp.ToNil());
        }

        private static void RenderImage(Active a)
        {
            int[] size;
            if (!a.ImageSize.TryGetValue(a.ImageKey, out size) || size == null)
                size = new[] { Dim(a, a.ImageKey, true), Dim(a, a.ImageKey, false) };
            int w = Math.Max(8, size[0]);
            int h = Math.Max(8, size[1]);

            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));   // 默认白底
                foreach (DrawOp op in a.Draw)
                {
                    if (op.Kind == 1)
                        dc.DrawRectangle(BrushOf(op.Color), null,
                            new Rect(op.X1, op.Y1, Math.Max(0, op.W), Math.Max(0, op.H)));
                    else if (op.Kind == 2)
                        dc.DrawLine(new Pen(BrushOf(op.Color), 1), new Point(op.X1, op.Y1), new Point(op.X2, op.Y2));
                    else if (op.Kind == 3)   // .sld 暂不解析，画占位框
                        dc.DrawRectangle(null, new Pen(Brushes.Gray, 1) { DashStyle = DashStyles.Dash },
                            new Rect(op.X1, op.Y1, Math.Max(0, op.W), Math.Max(0, op.H)));
                }
            }

            var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var image = new Image { Source = bitmap, Stretch = Stretch.None, Width = w, Height = h };

            FrameworkElement el = a.Host.Tile(a.ImageKey);
            var border = el as Border;
            if (border != null) { border.Child = image; return; }
            var content = el as ContentControl;
            if (content != null) content.Content = image;
        }

        private static Brush BrushOf(int dclColor)
        {
            // DCL 颜色索引：0 背景 1 红 2 黄 3 绿 4 青 5 蓝 6 洋红 7 前景(白/黑)。
            switch (dclColor)
            {
                case 1: return Brushes.Red;
                case 2: return Brushes.Yellow;
                case 3: return Brushes.Green;
                case 4: return Brushes.Cyan;
                case 5: return Brushes.Blue;
                case 6: return Brushes.Magenta;
                default: return Brushes.Black;
            }
        }

        // ==================================================================================
        //  兼容占位 / 状态
        // ==================================================================================

        [LispFunction("fdcl:new_position")]
        public static ResultBuffer NewPosition(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:new_position", delegate { return Lisp.ToNil(); }, Lisp.ToNil());
        }

        [LispFunction("fdcl:set_view")]
        public static ResultBuffer SetView(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:set_view", delegate { return Lisp.ToNil(); }, Lisp.ToNil());
        }

        [LispFunction("fdcl:ndcl-info")]
        public static ResultBuffer Info(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:ndcl-info", delegate
            {
                string state = _active != null
                    ? "活动对话框 " + _active.Name + "（id=" + _active.DclId + "）"
                    : "无活动对话框";
                return Lisp.ToStr("FDCL 原生 DCL 兼容层；已加载 " + Files.Count + " 个 DCL 文件；"
                    + state + "；回调求值=" + NativeDclEval.Describe());
            }, Lisp.ToNil());
        }

        // ==================================================================================
        //  脚本移植：把裸原生 DCL 函数名批量改成 fdcl: 前缀
        // ==================================================================================

        /// <summary>
        /// (fdcl:port_lsp "dcl-params.lsp" ["输出.lsp"])
        /// 因内建 subr 无法被覆盖，老脚本必须加 fdcl: 前缀才能在 FDCL 渲染器跑。本函数按词边界
        /// 批量替换（顶层调用与 action_tile 动作字符串一并改写），默认输出 &lt;原名&gt;.fdcl.lsp。
        /// </summary>
        [LispFunction("fdcl:port_lsp")]
        public static ResultBuffer PortLsp(ResultBuffer args)
        {
            return FdclGuard.Run("fdcl:port_lsp", delegate
            {
                string inPath = Lisp.Text(args, 0);
                if (string.IsNullOrEmpty(inPath)) return Lisp.ToNil();
                string full = FdclProjectLoader.ResolvePath(inPath) ?? inPath.Trim().Trim('"');
                if (!File.Exists(full)) { Log("port_lsp：文件不存在 " + full); return Lisp.ToNil(); }

                string output = Lisp.Text(args, 1);
                if (string.IsNullOrEmpty(output))
                {
                    output = Path.Combine(Path.GetDirectoryName(full) ?? string.Empty,
                        Path.GetFileNameWithoutExtension(full) + ".fdcl.lsp");
                }

                string text = FdclProjectLoader.ReadText(full);
                File.WriteAllText(output, NativeCall.Replace(text, "fdcl:$1"), new UTF8Encoding(true));
                Log("port_lsp：" + full + " → " + output);
                return Lisp.ToStr(output);
            }, Lisp.ToNil());
        }

        // 负向后顾避免把「fdcl:set_tile」「my_set_tile」再包一层。
        private static readonly Regex NativeCall = new Regex(
            @"(?<![\w:.\-])(load_dialog|unload_dialog|new_dialog|start_dialog|done_dialog|term_dialog|" +
            @"action_tile|set_tile|get_tile|mode_tile|start_list|add_list|end_list|" +
            @"dimx_tile|dimy_tile|start_image|end_image|fill_image|vector_image|slide_image|draw_slide|" +
            @"new_position|set_view)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // ==================================================================================
        //  事件接线
        // ==================================================================================

        private static void WireTileEvents(Active a)
        {
            if (a == null || a.Model == null || a.Host == null) return;
            var keys = new List<string>();
            CollectKeys(a.Model, keys);
            foreach (string key in keys)
            {
                string k = key;
                FrameworkElement el = a.Host.Tile(k);
                if (el == null) continue;

                var button = el as ButtonBase;
                if (button != null) { button.Click += delegate { Activate(a, k); }; continue; }

                var selector = el as Selector;   // ComboBox / ListBox
                if (selector != null)
                {
                    selector.SelectionChanged += delegate { if (a.Shown && !a.Suppress) Activate(a, k); };
                    continue;
                }

                var text = el as TextBox;
                if (text != null)
                {
                    text.KeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e)
                    {
                        if (e.Key == System.Windows.Input.Key.Enter && !a.Suppress) Activate(a, k);
                    };
                    text.LostFocus += delegate { if (a.Shown && !a.Suppress) Activate(a, k); };
                    continue;
                }

                var slider = el as Slider;
                if (slider != null)
                {
                    slider.PreviewMouseLeftButtonUp += delegate { if (a.Shown && !a.Suppress) Activate(a, k); };
                }
            }
        }

        private static void CollectKeys(FdclControl control, List<string> into)
        {
            if (control == null) return;
            if (!string.IsNullOrEmpty(control.Key)) into.Add(control.Key);
            foreach (FdclControl child in control.Children) CollectKeys(child, into);
        }

        /// <summary>控件被激活：查 action_tile 注册的表达式，交给求值桥执行。</summary>
        private static void Activate(Active a, string key)
        {
            if (a == null || a.Suppress) return;

            string expr;
            if (!a.Actions.TryGetValue(key, out expr) || string.IsNullOrEmpty(expr))
                expr = a.DefaultAction;

            if (string.IsNullOrEmpty(expr))
            {
                // 无 action_tile 时按原生 DCL 隐含语义：accept→1，cancel→0。
                if (string.Equals(key, "accept", StringComparison.OrdinalIgnoreCase)) DoDone(a, 1);
                else if (string.Equals(key, "cancel", StringComparison.OrdinalIgnoreCase)) DoDone(a, 0);
                return;
            }

            string value = string.Empty;
            try
            {
                object v = a.Host.ReadValue(key);
                value = v == null ? string.Empty : Convert.ToString(v, CultureInfo.InvariantCulture);
            }
            catch { }

            bool prev = a.Suppress;
            a.Suppress = true;
            try { NativeDclEval.RunAction(expr, key, value, 1); }
            catch (Exception ex) { Log("action_tile(" + key + ") 执行失败：" + ex.Message); }
            finally { a.Suppress = prev; }
        }

        private static void DoDone(Active a, int status)
        {
            if (a == null) return;
            a.Status = status;
            a.Done = true;
            try { if (a.Host != null) a.Host.Close("done"); } catch { }
        }

        // ==================================================================================
        //  辅助
        // ==================================================================================

        private static void DisposeActive()
        {
            Active a = _active;
            if (a == null) return;
            try { if (a.Host != null && a.Host.IsAlive) a.Host.Close("unload"); } catch { }
            _active = null;
        }

        private static void EnsureLayout(FdclFormHost host)
        {
            try
            {
                if (host == null || host.Window == null) return;
                var content = host.Window.Content as FrameworkElement;
                if (content == null) return;
                content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                content.Arrange(new Rect(0, 0, content.DesiredSize.Width, content.DesiredSize.Height));
                content.UpdateLayout();
            }
            catch { }
        }

        private static FdclControl FindControl(FdclControl parent, string key)
        {
            if (parent == null) return null;
            if (string.Equals(parent.Key, key, StringComparison.OrdinalIgnoreCase)) return parent;
            foreach (FdclControl child in parent.Children)
            {
                FdclControl found = FindControl(child, key);
                if (found != null) return found;
            }
            return null;
        }

        private static int ParseInt(string text)
        {
            int v;
            return int.TryParse((text ?? string.Empty).Trim(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out v) ? v : 0;
        }
    }

    /// <summary>
    /// action_tile 表达式的同步求值桥。原生 DCL 的动作表达式是任意 AutoLISP，必须在模态
    /// 期间同步求值，回调里的 set_tile / done_dialog 才会立刻生效。
    ///
    /// 实现：动态解析 CAD 核心模块导出的 acedEvaluateLisp（Cdecl/Unicode）并调用；取不到或
    /// 抛异常则回退 SendStringToExecute（异步，模态期实时性有限）。每次调用后用 acutRelRb 释放。
    ///
    /// ★ 该桥依赖 CAD 未公开但广泛存在的导出，必须在目标 CAD 版本上实测。
    /// </summary>
    internal static class NativeDclEval
    {
        private static int _mode = 1;          // 0=仅异步 1=优先同步(默认) 2=关闭
        private static bool _resolved;
        private static IntPtr _evalPtr;
        private static IntPtr _relRbPtr;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private delegate int AcedEvaluateLispW([MarshalAs(UnmanagedType.LPWStr)] string expr, out IntPtr result);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int AcutRelRb(IntPtr rb);

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string moduleName);

        [DllImport("kernel32", CharSet = CharSet.Ansi, SetLastError = true,
            BestFitMapping = false, ThrowOnUnmappableChar = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string procName);

        public static void RunAction(string expr, string key, string value, int reason)
        {
            if (string.IsNullOrEmpty(expr)) return;
            string code = BuildCode(expr, key, value, reason);
            if (_mode != 0 && TrySync(code)) return;
            DispatchAsync(code);
        }

        public static string Describe()
        {
            if (_mode == 2) return "关闭";
            if (TryResolve()) return "同步(acedEvaluateLisp)";
            return "异步(SendStringToExecute，模态回调实时性有限)";
        }

        private static string BuildCode(string expr, string key, string value, int reason)
        {
            var sb = new StringBuilder();
            sb.Append("(progn (setq $key ").Append(Quote(key));
            sb.Append(" $value ").Append(Quote(value));
            sb.Append(" $reason ").Append(reason.ToString(CultureInfo.InvariantCulture));
            sb.Append(") ").Append(expr).Append(')');
            return sb.ToString();
        }

        private static string Quote(string s)
        {
            if (s == null) return "\"\"";
            return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        private static bool TrySync(string code)
        {
            if (!TryResolve()) return false;
            try
            {
                var fn = (AcedEvaluateLispW)Marshal.GetDelegateForFunctionPointer(
                    _evalPtr, typeof(AcedEvaluateLispW));
                IntPtr result;
                int rc = fn(code, out result);
                if (result != IntPtr.Zero && _relRbPtr != IntPtr.Zero)
                {
                    try
                    {
                        var rel = (AcutRelRb)Marshal.GetDelegateForFunctionPointer(_relRbPtr, typeof(AcutRelRb));
                        rel(result);
                    }
                    catch { }
                }
                if (rc != 5100) FdclSession.Log("[ndcl] acedEvaluateLisp 返回码 " + rc);   // 5100 == RTNORM
                // 已同步执行过（无论成败），不再回退异步，避免二次执行。
                return true;
            }
            catch (Exception ex)
            {
                FdclSession.Log("[ndcl] 同步求值失败，改异步：" + ex.Message);
                _mode = 0;
                return false;
            }
        }

        private static bool TryResolve()
        {
            if (_resolved) return _evalPtr != IntPtr.Zero;
            _resolved = true;

            // 主模块优先，再试各 CAD 常见核心/主模块名；用 GetProcAddress 动态取址，不硬编码厂商。
            string[] modules =
            {
                null, "accore.dll", "acad.exe", "ZWCAD.exe", "ZwCore.dll",
                "gcad.exe", "GstarCAD.exe", "GrxCAD.dll"
            };

            foreach (string module in modules)
            {
                IntPtr handle;
                try { handle = GetModuleHandle(module); }
                catch { continue; }
                if (handle == IntPtr.Zero) continue;

                IntPtr evalPtr = GetProcAddress(handle, "acedEvaluateLisp");
                if (evalPtr == IntPtr.Zero) continue;

                _evalPtr = evalPtr;
                _relRbPtr = GetProcAddress(handle, "acutRelRb");
                FdclSession.Log("[ndcl] 找到 acedEvaluateLisp（模块 "
                    + (module ?? "主模块") + "），action_tile 走同步求值");
                return true;
            }

            FdclSession.Log("[ndcl] 未找到 acedEvaluateLisp，action_tile 回退异步（模态回调实时性有限）");
            return false;
        }

        private static void DispatchAsync(string code)
        {
            try
            {
                var doc = AcApp.DocumentManager.MdiActiveDocument;
                if (doc != null) doc.SendStringToExecute(code + "\n", true, false, false);
            }
            catch (Exception ex)
            {
                FdclSession.Log("[ndcl] 异步派发失败：" + ex.Message);
            }
        }
    }
}
