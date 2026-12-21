using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// FDCL 键位绑定引擎：把任意键盘键 / 鼠标键 / 滚轮 映射到表单上的某个控件（通常是按钮）。
    ///
    /// 写法（大小写不敏感，`+` 连接修饰键）：
    ///   enter / return / 回车, escape / esc, tab, space, backspace, delete, insert,
    ///   home, end, pageup, pagedown, up/down/left/right, f1…f24, a…z, 0…9,
    ///   plus/minus/comma/period/slash/semicolon/quote/backslash/lbracket/rbracket,
    ///   num0…num9 / numadd / numsubtract / nummultiply / numdivide / numdecimal,
    ///   ctrl+s, alt+f5, shift+tab, ctrl+alt+x, win+e（修饰键严格匹配）
    ///   lmb/left/左键, rmb/right/右键, mmb/middle/中键, x1/xbutton1, x2/xbutton2,
    ///   wheelup, wheeldown, dblclick（左键双击）
    ///
    /// 语义：命中即"等于用户点了该控件"——按钮走 ClickEvent（accept/cancel 关窗语义、
    /// 已注册的 #OnClicked 回调照常触发）；非按钮控件派发 #OnClicked。
    ///
    /// 保护：焦点在文本框 / 可编辑下拉里时，字母、数字、空格、退格等"输入用键"不抢
    /// （带 Ctrl/Alt 的组合仍生效）。
    /// </summary>
    internal static class FdclKeyBinding
    {
        internal sealed class Binding
        {
            public string Spec = string.Empty;
            public string TileKey = string.Empty;
            public Key Key = Key.None;
            public Key AltKey = Key.None;
            public ModifierKeys Mods = ModifierKeys.None;
            public bool IsMouse;
            public bool IsWheel;
            public int WheelSign;
            public MouseButton Button = MouseButton.Left;
            public int ClickCount = 1;
            public bool TypingKey;
            /// <summary>为空时用宿主默认激活（等于点击）；UI 动态界面用它走自己的派发链。</summary>
            public Action<string> Activate;
        }

        // ---------------- 键名表 ----------------

        private static readonly Dictionary<string, Key> Keys = BuildKeyMap();

        private static Dictionary<string, Key> BuildKeyMap()
        {
            return new Dictionary<string, Key>(StringComparer.OrdinalIgnoreCase)
            {
                { "enter", Key.Enter }, { "return", Key.Enter }, { "回车", Key.Enter },
                { "escape", Key.Escape }, { "esc", Key.Escape }, { "取消键", Key.Escape },
                { "tab", Key.Tab }, { "space", Key.Space }, { "spacebar", Key.Space }, { "空格", Key.Space },
                { "backspace", Key.Back }, { "bs", Key.Back }, { "back", Key.Back },
                { "delete", Key.Delete }, { "del", Key.Delete },
                { "insert", Key.Insert }, { "ins", Key.Insert },
                { "home", Key.Home }, { "end", Key.End },
                { "pageup", Key.PageUp }, { "pgup", Key.PageUp }, { "prior", Key.PageUp },
                { "pagedown", Key.PageDown }, { "pgdn", Key.PageDown }, { "next", Key.PageDown },
                { "up", Key.Up }, { "arrowup", Key.Up },
                { "down", Key.Down }, { "arrowdown", Key.Down },
                { "left", Key.Left }, { "arrowleft", Key.Left },
                { "right", Key.Right }, { "arrowright", Key.Right },
                { "capslock", Key.CapsLock }, { "numlock", Key.NumLock }, { "scrolllock", Key.Scroll },
                { "pause", Key.Pause }, { "printscreen", Key.PrintScreen }, { "apps", Key.Apps },
                { "plus", Key.OemPlus }, { "equal", Key.OemPlus },
                { "minus", Key.OemMinus },
                { "comma", Key.OemComma }, { "period", Key.OemPeriod }, { "dot", Key.OemPeriod },
                { "slash", Key.OemQuestion }, { "semicolon", Key.OemSemicolon },
                { "quote", Key.OemQuotes }, { "backslash", Key.OemBackslash },
                { "lbracket", Key.OemOpenBrackets }, { "rbracket", Key.OemCloseBrackets }
            };
        }

        private static readonly Dictionary<string, ModifierKeys> ModNames = new Dictionary<string, ModifierKeys>(StringComparer.OrdinalIgnoreCase)
        {
            { "ctrl", ModifierKeys.Control }, { "control", ModifierKeys.Control }, { "ctl", ModifierKeys.Control },
            { "shift", ModifierKeys.Shift },
            { "alt", ModifierKeys.Alt },
            { "win", ModifierKeys.Windows }, { "windows", ModifierKeys.Windows }
        };

        private static readonly Dictionary<string, MouseButton> MouseButtons = new Dictionary<string, MouseButton>(StringComparer.OrdinalIgnoreCase)
        {
            { "lmb", MouseButton.Left }, { "left", MouseButton.Left }, { "mouseleft", MouseButton.Left }, { "左键", MouseButton.Left },
            { "rmb", MouseButton.Right }, { "right", MouseButton.Right }, { "mouseright", MouseButton.Right }, { "右键", MouseButton.Right },
            { "mmb", MouseButton.Middle }, { "middle", MouseButton.Middle }, { "mousemiddle", MouseButton.Middle },
            { "中键", MouseButton.Middle }, { "鼠标中键", MouseButton.Middle },
            { "x1", MouseButton.XButton1 }, { "xbutton1", MouseButton.XButton1 }, { "侧键1", MouseButton.XButton1 },
            { "x2", MouseButton.XButton2 }, { "xbutton2", MouseButton.XButton2 }, { "侧键2", MouseButton.XButton2 }
        };

        // ---------------- 解析 ----------------

        public static bool TryParse(string spec, out Binding binding)
        {
            string why;
            return TryParse(spec, out binding, out why);
        }

        public static bool TryParse(string spec, out Binding binding, out string why)
        {
            binding = null;
            why = null;
            string text = (spec ?? string.Empty).Trim();
            if (text.Length == 0) { why = "键名为空"; return false; }
            text = text.Replace(" ", string.Empty).ToLowerInvariant();

            var b = new Binding { Spec = text };

            if (text == "dblclick" || text == "doubleclick" || text == "双击")
            {
                b.IsMouse = true; b.Button = MouseButton.Left; b.ClickCount = 2;
                binding = b; return true;
            }
            if (text == "wheelup" || text == "wheel+")
            {
                b.IsWheel = true; b.WheelSign = 1; binding = b; return true;
            }
            if (text == "wheeldown" || text == "wheel-" || text == "wheeldn")
            {
                b.IsWheel = true; b.WheelSign = -1; binding = b; return true;
            }
            MouseButton plain;
            if (MouseButtons.TryGetValue(text, out plain))
            {
                b.IsMouse = true; b.Button = plain; binding = b; return true;
            }

            string[] parts = text.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) { why = "键名为空"; return false; }

            ModifierKeys mods = ModifierKeys.None;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                ModifierKeys m;
                if (!ModNames.TryGetValue(parts[i], out m)) { why = "未知修饰键：" + parts[i]; return false; }
                mods |= m;
            }
            string keyName = parts[parts.Length - 1];

            MouseButton mb;
            if (MouseButtons.TryGetValue(keyName, out mb))
            {
                b.IsMouse = true; b.Button = mb; b.Mods = mods; binding = b; return true;
            }

            Key key, alt;
            if (!TryKey(keyName, out key, out alt)) { why = "未知键名：" + keyName; return false; }
            b.Key = key; b.AltKey = alt; b.Mods = mods; b.TypingKey = IsTypingKey(key);
            binding = b;
            return true;
        }

        private static bool TryKey(string name, out Key key, out Key alt)
        {
            key = Key.None; alt = Key.None;
            if (string.IsNullOrEmpty(name)) return false;
            if (Keys.TryGetValue(name, out key)) return true;

            if (name.Length == 1)
            {
                char c = name[0];
                if (c >= 'a' && c <= 'z') { key = Key.A + (c - 'a'); return true; }
                if (c >= '0' && c <= '9') { key = Key.D0 + (c - '0'); alt = Key.NumPad0 + (c - '0'); return true; }
            }

            if (name.Length >= 2 && name[0] == 'f')
            {
                int n;
                if (int.TryParse(name.Substring(1), out n) && n >= 1 && n <= 24) { key = Key.F1 + (n - 1); return true; }
            }

            if (name.StartsWith("num", StringComparison.Ordinal))
            {
                string rest = name.Substring(3);
                int n;
                if (int.TryParse(rest, out n) && n >= 0 && n <= 9) { key = Key.NumPad0 + n; return true; }
                switch (rest)
                {
                    case "add": key = Key.Add; return true;
                    case "subtract": key = Key.Subtract; return true;
                    case "multiply": key = Key.Multiply; return true;
                    case "divide": key = Key.Divide; return true;
                    case "decimal": key = Key.Decimal; return true;
                    case "enter": key = Key.Enter; return true;
                }
            }
            return false;
        }

        private static bool IsTypingKey(Key key)
        {
            if (key >= Key.A && key <= Key.Z) return true;
            if (key >= Key.D0 && key <= Key.D9) return true;
            if (key >= Key.NumPad0 && key <= Key.NumPad9) return true;
            if (key == Key.Space || key == Key.Back || key == Key.Delete) return true;
            if (key == Key.Left || key == Key.Right || key == Key.Up || key == Key.Down) return true;
            if (key == Key.Home || key == Key.End || key == Key.OemComma || key == Key.OemPeriod
                || key == Key.OemMinus || key == Key.OemPlus || key == Key.OemQuestion) return true;
            return false;
        }

        /// <summary>解析 "escape=cancel;mmb=ok;ctrl+s=save" 多条绑定；分隔符 ; 换行。</summary>
        public static List<Binding> ParsePairs(string raw, out List<string> problems)
        {
            var result = new List<Binding>();
            problems = new List<string>();
            if (string.IsNullOrEmpty(raw)) return result;

            string[] pairs = raw.Split(new[] { ';', '；', ',', '，', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string pair in pairs)
            {
                string item = pair.Trim();
                if (item.Length == 0 || item.StartsWith("#", StringComparison.Ordinal)) continue;
                int eq = item.IndexOf('=');
                if (eq <= 0)
                {
                    eq = item.IndexOf(':');
                    if (eq <= 0)
                    {
                        int sp = item.LastIndexOf(' ');
                        if (sp > 0) eq = sp;
                    }
                }
                if (eq <= 0) { problems.Add("无法识别的绑定：" + item + "（应为 键=控件键）"); continue; }

                string spec = item.Substring(0, eq).Trim();
                string tile = item.Substring(eq + 1).Trim().Trim('"');
                if (tile.Length == 0) { problems.Add("绑定缺少控件键：" + item); continue; }

                Binding b;
                string why;
                if (!TryParse(spec, out b, out why)) { problems.Add(item + "：" + why); continue; }
                b.TileKey = tile;
                result.Add(b);
            }
            return result;
        }

        /// <summary>键盘匹配（修饰键严格相等；数字键与小键盘互相兼容）。</summary>
        public static bool Matches(Binding b, Key key, ModifierKeys mods)
        {
            if (b == null || b.IsMouse || b.IsWheel) return false;
            if (b.Key != key && b.AltKey != key) return false;
            return b.Mods == mods;
        }

        /// <summary>鼠标键匹配。</summary>
        public static bool MatchesMouse(Binding b, MouseButton button, int clickCount, ModifierKeys mods)
        {
            if (b == null || !b.IsMouse || b.IsWheel) return false;
            if (b.Button != button) return false;
            if (b.ClickCount > 1 && clickCount < b.ClickCount) return false;
            return b.Mods == mods;
        }

        /// <summary>滚轮匹配（delta &gt;= 0 视为向上）。</summary>
        public static bool MatchesWheel(Binding b, int delta, ModifierKeys mods)
        {
            if (b == null || !b.IsWheel) return false;
            int sign = delta >= 0 ? 1 : -1;
            if (b.WheelSign != sign) return false;
            return b.Mods == mods;
        }

        // ---------------- 安装与匹配 ----------------

        private static readonly object AttachedMarker = new object();
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, object> Attached =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Window, object>();

        /// <summary>
        /// 把绑定挂到窗口（幂等：同窗口只挂一次；列表按引用读取，之后追加立即生效）。
        /// activate 是默认激活函数，绑定自己带 Activate 时优先用它。
        /// </summary>
        public static void Attach(Window window, IList<Binding> bindings, Action<string> activate,
                                  Func<bool> isClosed, Action<string> log)
        {
            if (window == null || bindings == null || activate == null) return;
            // 没有键位绑定就不挂 PreviewKeyDown/MouseDown/MouseWheel：
            // 绝大多数表单没有 shortcuts，没必要让每一次点击/按键都先经过三层隧道事件。
            // 之后运行期 BindKey 追加绑定时会再调 Attach（此时 Attached 里还没有本窗口，会真正挂上）。
            if (bindings.Count == 0) return;
            object dummy;
            if (Attached.TryGetValue(window, out dummy)) return;
            try { Attached.Add(window, AttachedMarker); }
            catch { return; }

            window.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (isClosed != null && isClosed()) return;
                Key key = e.Key == Key.System ? e.SystemKey : e.Key;
                ModifierKeys mods = Keyboard.Modifiers;
                for (int i = 0; i < bindings.Count; i++)
                {
                    Binding b = bindings[i];
                    if (!Matches(b, key, mods)) continue;
                    // 只有真的命中了绑定才查当前焦点是不是输入框
                    if (b.TypingKey && (mods & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 && IsTextInputFocused()) continue;
                    e.Handled = true;
                    if (log != null) { try { log("键位 " + b.Spec + " -> " + b.TileKey); } catch { } }
                    try { (b.Activate ?? activate)(b.TileKey); }
                    catch (Exception ex) { if (log != null) { try { log("键位执行异常（已拦下）" + b.Spec + "：" + ex.Message); } catch { } } }
                    return;
                }
            };

            window.PreviewMouseDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (isClosed != null && isClosed()) return;
                ModifierKeys mods = Keyboard.Modifiers;
                for (int i = 0; i < bindings.Count; i++)
                {
                    Binding b = bindings[i];
                    if (!MatchesMouse(b, e.ChangedButton, e.ClickCount, mods)) continue;
                    if (b.TypingKey && (mods & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 && IsTextInputFocused()) continue;
                    e.Handled = true;
                    if (log != null) { try { log("鼠标键 " + b.Spec + " -> " + b.TileKey); } catch { } }
                    try { (b.Activate ?? activate)(b.TileKey); }
                    catch (Exception ex) { if (log != null) { try { log("鼠标键执行异常（已拦下）" + b.Spec + "：" + ex.Message); } catch { } } }
                    return;
                }
            };

            window.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e)
            {
                if (isClosed != null && isClosed()) return;
                ModifierKeys mods = Keyboard.Modifiers;
                for (int i = 0; i < bindings.Count; i++)
                {
                    Binding b = bindings[i];
                    if (!MatchesWheel(b, e.Delta, mods)) continue;
                    e.Handled = true;
                    if (log != null) { try { log("滚轮 " + b.Spec + " -> " + b.TileKey); } catch { } }
                    try { (b.Activate ?? activate)(b.TileKey); }
                    catch (Exception ex) { if (log != null) { try { log("滚轮键执行异常（已拦下）" + b.Spec + "：" + ex.Message); } catch { } } }
                    return;
                }
            };
        }

        private static bool IsTextInputFocused()
        {
            try
            {
                var focused = Keyboard.FocusedElement as DependencyObject;
                if (focused == null) return false;
                if (focused is TextBox || focused is RichTextBox || focused is PasswordBox) return true;
                var combo = focused as ComboBox;
                if (combo != null && combo.IsEditable) return true;
            }
            catch { }
            return false;
        }

        /// <summary>文档 / 帮助用的键名清单。</summary>
        public static string[] SupportedNames()
        {
            var list = new List<string>();
            list.AddRange(Keys.Keys);
            list.AddRange(MouseButtons.Keys);
            list.AddRange(new[]
            {
                "a…z", "0…9", "f1…f24", "num0…num9", "numadd", "numsubtract", "nummultiply",
                "numdivide", "numdecimal", "ctrl+键", "shift+键", "alt+键", "win+键",
                "wheelup", "wheeldown", "dblclick"
            });
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list.ToArray();
        }

        public static string Describe()
        {
            return "键盘：enter escape tab space backspace delete insert home end pageup pagedown "
                 + "up down left right f1-f24 a-z 0-9 num0-9 标点 name；组合：ctrl+ alt+ shift+ win+；"
                 + "鼠标：lmb rmb mmb x1 x2 wheelup wheeldown dblclick；中文：中键/左键/右键/回车/空格";
        }
    }
}
