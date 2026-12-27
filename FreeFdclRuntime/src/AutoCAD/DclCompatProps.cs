using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
// 平台命名空间（Autodesk.AutoCAD / ZwSoft.ZwCAD / Gssoft.Gscad）由 PlatformUsings.cs 统一映射。
// 说明：本文件是 OpenDCL 官方 320 个 Control-Get<Prop> / Control-Set<Prop> 属性访问器的后端。
//       能落到 WPF 真实属性的（Text/Value/Enabled/Visible/位置尺寸/颜色/字体/列表…）直接读写控件；
//       纯 OpenDCL 设计期属性（TabStyle、BorderStyle、ColumnCaptionList…）按声明类型保存在
//       控件级状态袋里，保证 Get/Set 往返一致、不再落 Unsupported。

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// 控件属性访问器（dcl-Control-Get&lt;Prop&gt; / dcl-Control-Set&lt;Prop&gt;）的统一实现。
    /// </summary>
    internal static class FdclControlProps
    {
        internal enum Kind
        {
            Bool,
            Int,
            Float,
            Str,
            Color,
            List,
            Picture
        }

        // 官方属性名清单（按 Get 返回值类型分组；161 个属性，320 个访问器）。
        // "ToolTip" 官方只有 SetToolTip，这里按 String 处理；"Property" 由 DclCompatApi 单独分派。
        private const string BoolNames =
            "AllowResizing AsReadOnly AutoHScroll AutoSize AutoVScroll AutoWrap BeginGroup CreationPrompt " +
            "DisableNoScroll DragnDropAllowBegin DragnDropAllowDrop EditLabels Enabled ExtCanBeDiff FileMustExist FontBold " +
            "FontItalic FontStrikeout FontUnderline FullRowSelect GridLines HScrollBar HasButtons HasLines " +
            "IconAutoArrange IsTabStop KeepFocus LabelWrap LinesAtRoot MultiColumn MultiRow MultipleSelection " +
            "NoIntegralHeight OverwritePrompt PathMustExist ReadOnly ReturnAsTab RowHeader ShowCancel ShowHelp " +
            "ShowNameLabel ShowNameTextBox ShowOK ShowOrbitCircles ShowReadOnlyCheckBox ShowSelectAlways ShowTicks ShowTypeComboBox " +
            "ShowTypeLabel SingleClickExpand SmoothProgress Sorted TabFixedWidth TitleBar ToolTipBalloon ToolTipLine " +
            "UseVisualStyle VScrollBar Visible";

        private const string IntNames =
            "AltOrientation BlockListStyle BorderStyle BottomFromBottom ClosestInside ClosestOutside ColumnWidth ComboBoxStyle " +
            "CurrentSelection DockableSides DropdownHeight EdgeStyle EventInvoke FileExplorerStyle FilterStyle FontSize " +
            "GraphicButtonStyle Height IconAlignment IconXSpacing IconYSpacing Indent InsertOrXref InterfaceMode " +
            "Justification LabelAlignment LargeChange Left LeftFromRight LegendType ListViewStyle MarginLeft " +
            "MarginRight MaxHeight MaxValue MaxWidth MinHeight MinTabWidth MinValue MinWidth " +
            "Orientation RenderMode RightFromRight RowHeight SelectionStyle SmallChange Sorting TabStyle " +
            "TextLimit TickFrequency Top TopFromBottom UseBottomFromBottom UseLeftFromRight UseRightFromRight UseTopFromBottom " +
            "Value Width ImageList";

        private const string FloatNames = "HatchScale";

        private const string StringNames =
            "BlockName Caption CaptionMinute CaptionMinutes CaptionRemaining CaptionSecond CaptionSeconds Filter " +
            "Font Hyperlink OptionsTabCaption Text TitleBarText ToolTip ToolTipMainText ToolTipTitle";

        private const string ColorNames = "AlternatingColor BackColor ForeColor ToolTipTitleColor";

        private const string ListNames =
            "ButtonCaptionList ButtonToolTipList ColumnAlignmentList ColumnAlternateImageList ColumnCaptionList ColumnDefaultImageList ColumnImageList ColumnListImages " +
            "ColumnListItems ColumnStyleList ColumnWidthList ItemData List ListImages TabCaptionList TabImageList " +
            "TabToolTipList";

        private const string PictureNames = "MouseOverPicture Picture TitleBarIcon ToolTipPicture";

        private static readonly Dictionary<string, Kind> Kinds = BuildKinds();

        // 控件级属性状态袋：Weak 引用，控件释放后自动回收，不会拖住 WPF 对象。
        private static readonly ConditionalWeakTable<FrameworkElement, Dictionary<string, object>> State =
            new ConditionalWeakTable<FrameworkElement, Dictionary<string, object>>();

        private static Dictionary<string, Kind> BuildKinds()
        {
            var map = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase);
            foreach (string n in BoolNames.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) map[n] = Kind.Bool;
            foreach (string n in IntNames.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) map[n] = Kind.Int;
            foreach (string n in FloatNames.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) map[n] = Kind.Float;
            foreach (string n in StringNames.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) map[n] = Kind.Str;
            foreach (string n in ColorNames.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) map[n] = Kind.Color;
            foreach (string n in ListNames.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) map[n] = Kind.List;
            foreach (string n in PictureNames.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) map[n] = Kind.Picture;
            map["Property"] = Kind.Str;
            return map;
        }

        internal static int KnownCount { get { return Kinds.Count; } }

        internal static bool IsKnown(string prop)
        {
            return !string.IsNullOrEmpty(prop) && Kinds.ContainsKey(prop);
        }

        internal static bool IsListProperty(string prop)
        {
            Kind kind;
            return !string.IsNullOrEmpty(prop) && Kinds.TryGetValue(prop, out kind) && kind == Kind.List;
        }

        // ---------------- 状态袋 ----------------

        private static bool TryStored(FrameworkElement el, string prop, out object value)
        {
            value = null;
            if (el == null || string.IsNullOrEmpty(prop)) return false;
            Dictionary<string, object> bag;
            return State.TryGetValue(el, out bag) && bag.TryGetValue(prop, out value);
        }

        private static void Store(FrameworkElement el, string prop, object value)
        {
            if (el == null || string.IsNullOrEmpty(prop)) return;
            Dictionary<string, object> bag = State.GetValue(el, delegate { return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase); });
            bag[prop] = value;
        }

        private static T StoredAs<T>(FrameworkElement el, string prop, T fallback)
        {
            object value;
            if (!TryStored(el, prop, out value) || value == null) return fallback;
            if (value is T) return (T)value;
            try { return (T)Convert.ChangeType(value, typeof(T), CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        private static int StoredInt(FrameworkElement el, string prop, int fallback)
        {
            return StoredAs(el, prop, fallback);
        }

        // ---------------- 输入值转换 ----------------

        internal static string AsText(object raw)
        {
            if (raw == null) return string.Empty;
            string s = raw as string;
            if (s != null) return s;
            if (raw is bool) return (bool)raw ? "1" : "0";
            var list = raw as IList<string>;
            if (list != null) return list.Count > 0 ? (list[0] ?? string.Empty) : string.Empty;
            try { return Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty; }
            catch { return string.Empty; }
        }

        private static bool AsBool(object raw)
        {
            if (raw is bool) return (bool)raw;
            if (raw is int) return (int)raw != 0;
            if (raw is double) return Math.Abs((double)raw) > double.Epsilon;
            return FdclFormHost.IsOn(AsText(raw));
        }

        private static bool TryInt(object raw, out int value)
        {
            value = 0;
            if (raw == null) return false;
            if (raw is int) { value = (int)raw; return true; }
            if (raw is bool) { value = (bool)raw ? 1 : 0; return true; }
            if (raw is short) { value = (short)raw; return true; }
            if (raw is long) { value = (int)(long)raw; return true; }
            if (raw is double) { value = (int)Math.Round((double)raw); return true; }
            if (raw is float) { value = (int)Math.Round((float)raw); return true; }
            string text = AsText(raw).Trim();
            if (text.Length == 0) return false;
            int parsed;
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)) { value = parsed; return true; }
            double dv;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out dv)) { value = (int)Math.Round(dv); return true; }
            return false;
        }

        private static bool TryDouble(object raw, out double value)
        {
            value = 0;
            if (raw == null) return false;
            if (raw is double) { value = (double)raw; return true; }
            if (raw is float) { value = (float)raw; return true; }
            if (raw is int) { value = (int)raw; return true; }
            if (raw is short) { value = (short)raw; return true; }
            if (raw is long) { value = (long)raw; return true; }
            string text = AsText(raw).Trim();
            if (text.Length == 0) return false;
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static List<string> AsList(object raw)
        {
            var list = raw as List<string>;
            if (list != null) return list;
            var other = raw as IList<string>;
            if (other != null) return new List<string>(other);
            if (raw == null) return new List<string>();
            string text = AsText(raw);
            if (text.Length == 0) return new List<string>();
            return new List<string>(text.Replace("\r\n", "\n").Replace('\r', '\n').Split(new[] { '\n', '|' }, StringSplitOptions.None));
        }

        internal static ResultBuffer ToResult(object value)
        {
            if (value == null) return Lisp.ToNil();
            if (value is bool) return (bool)value ? Lisp.ToT() : Lisp.ToNil();
            if (value is int) return Lisp.ToInt((int)value);
            if (value is short) return Lisp.ToInt((short)value);
            if (value is long) return Lisp.ToInt(unchecked((int)(long)value));
            if (value is double) return Lisp.ToReal((double)value);
            if (value is float) return Lisp.ToReal((float)value);
            var list = value as IEnumerable<string>;
            if (list != null) return Lisp.ToStrList(list);
            return Lisp.ToStr(AsText(value));
        }

        private static object Coerce(object value, Kind kind)
        {
            if (value == null) return DefaultOf(kind);
            switch (kind)
            {
                case Kind.Bool: return value is bool ? value : AsBool(value);
                case Kind.Int:
                case Kind.Picture:
                {
                    int i;
                    return TryInt(value, out i) ? (object)i : 0;
                }
                case Kind.Float:
                {
                    double d;
                    return TryDouble(value, out d) ? (object)d : 0.0;
                }
                case Kind.List: return AsList(value);
                default: return AsText(value);
            }
        }

        private static object DefaultOf(Kind kind)
        {
            switch (kind)
            {
                case Kind.Bool: return false;
                case Kind.Int: return 0;
                case Kind.Picture: return 0;
                case Kind.Float: return 0.0;
                case Kind.List: return new List<string>();
                default: return string.Empty;
            }
        }

        // ---------------- Get ----------------

        internal static bool TryGet(FdclFormHost host, string key, FrameworkElement el, string prop, out object value)
        {
            value = null;
            if (el == null || string.IsNullOrEmpty(prop)) return false;
            Kind kind;
            if (!Kinds.TryGetValue(prop, out kind)) return false;
            string lower = prop.ToLowerInvariant();
            switch (lower)
            {
                case "enabled":
                    value = host != null ? host.IsTileEnabled(key) : el.IsEnabled;
                    return true;
                case "visible":
                    value = host != null ? host.IsTileVisible(key) : el.Visibility == Visibility.Visible;
                    return true;
                case "text":
                case "caption":
                    value = ReadDisplayText(host, key, el);
                    return true;
                case "value":
                    value = ReadValueObject(host, key, el);
                    return true;
                case "left":
                    value = ReadPos(el, true, StoredInt(el, prop, 0));
                    return true;
                case "top":
                    value = ReadPos(el, false, StoredInt(el, prop, 0));
                    return true;
                case "width":
                    value = ReadSize(el, true, StoredInt(el, prop, 0));
                    return true;
                case "height":
                    value = ReadSize(el, false, StoredInt(el, prop, 0));
                    return true;
                case "backcolor":
                    value = ReadColor(el, true);
                    return true;
                case "forecolor":
                    value = ReadColor(el, false);
                    return true;
                case "fontsize":
                    value = ReadFontSize(el, StoredInt(el, prop, 0));
                    return true;
                case "fontbold":
                    value = ReadFontBold(el, StoredAs(el, prop, false));
                    return true;
                case "fontitalic":
                    value = ReadFontItalic(el, StoredAs(el, prop, false));
                    return true;
                case "fontunderline":
                    value = ReadFontDecor(el, true, StoredAs(el, prop, false));
                    return true;
                case "fontstrikeout":
                    value = ReadFontDecor(el, false, StoredAs(el, prop, false));
                    return true;
                case "font":
                    value = ReadFontFamily(el, StoredAs(el, prop, string.Empty));
                    return true;
                case "readonly":
                    value = ReadReadOnly(el, StoredAs(el, prop, false));
                    return true;
                case "istabstop":
                {
                    object stored;
                    value = TryStored(el, prop, out stored) ? Coerce(stored, kind) : (object)el.Focusable;
                    return true;
                }
                case "textlimit":
                    value = ReadTextLimit(el, StoredInt(el, prop, 0));
                    return true;
                case "list":
                    value = ReadList(el);
                    return true;
                case "currentselection":
                {
                    var combo = el as ComboBox;
                    if (combo != null) { value = combo.SelectedIndex; return true; }
                    var list = el as ListBox;
                    if (list != null) { value = list.SelectedIndex; return true; }
                    object stored;
                    value = TryStored(el, prop, out stored) ? Coerce(stored, kind) : 0;
                    return true;
                }
                case "minvalue":
                    value = ReadRangeInt(el, "min", StoredInt(el, prop, 0));
                    return true;
                case "maxvalue":
                    value = ReadRangeInt(el, "max", StoredInt(el, prop, 0));
                    return true;
                case "largechange":
                    value = ReadRangeInt(el, "large", StoredInt(el, prop, 0));
                    return true;
                case "smallchange":
                    value = ReadRangeInt(el, "small", StoredInt(el, prop, 0));
                    return true;
                case "tickfrequency":
                {
                    var slider = el as Slider;
                    if (slider != null) { value = (int)Math.Round(slider.TickFrequency); return true; }
                    value = StoredInt(el, prop, 0);
                    return true;
                }
                case "tooltip":
                case "tooltipmaintext":
                    value = ReadToolTip(el, StoredAs(el, prop, string.Empty));
                    return true;
            }

            object storedValue;
            if (TryStored(el, prop, out storedValue))
            {
                value = Coerce(storedValue, kind);
                return true;
            }
            value = DefaultOf(kind);
            return true;
        }

        private static string ReadDisplayText(FdclFormHost host, string key, FrameworkElement el)
        {
            var box = el as TextBox;
            if (box != null) return box.Text ?? string.Empty;
            var password = el as PasswordBox;
            if (password != null) return password.Password ?? string.Empty;
            var rich = el as System.Windows.Controls.RichTextBox;
            if (rich != null)
            {
                object rv = host != null ? host.ReadValue(key) : null;
                return rv == null ? string.Empty : Convert.ToString(rv, CultureInfo.InvariantCulture) ?? string.Empty;
            }
            var block = el as TextBlock;
            if (block != null) return block.Text ?? string.Empty;
            var combo = el as ComboBox;
            if (combo != null)
            {
                if (combo.SelectedItem != null) return ItemText(combo.SelectedItem);
                return combo.Text ?? string.Empty;
            }
            var list = el as ListBox;
            if (list != null) return list.SelectedItem == null ? string.Empty : ItemText(list.SelectedItem);
            var content = el as ContentControl;
            if (content != null)
            {
                string s = content.Content as string;
                if (s != null) return s;
                var inner = content.Content as TextBlock;
                if (inner != null) return inner.Text ?? string.Empty;
                if (content.Content is Image) return StoredAs(el, "caption", string.Empty);
            }
            object value = host != null ? host.ReadValue(key) : null;
            return value == null ? string.Empty : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        }

        private static string ItemText(object item)
        {
            if (item == null) return string.Empty;
            var content = item as ContentControl;
            if (content != null && content.Content != null)
                return Convert.ToString(content.Content, CultureInfo.InvariantCulture) ?? string.Empty;
            return Convert.ToString(item, CultureInfo.InvariantCulture) ?? string.Empty;
        }

        private static object ReadValueObject(FdclFormHost host, string key, FrameworkElement el)
        {
            if (el is TextBox || el is PasswordBox || el is System.Windows.Controls.RichTextBox
                || el is CheckBox || el is ToggleButton || el is RadioButton
                || el is ComboBox || el is ListBox || el is Slider || el is System.Windows.Controls.Primitives.ScrollBar || el is ProgressBar || el is DatePicker)
            {
                return host != null ? host.ReadValue(key) : null;
            }
            object stored;
            if (TryStored(el, "value", out stored)) return stored;
            return 0;
        }

        private static int ReadPos(FrameworkElement el, bool left, int fallback)
        {
            double v = left ? Canvas.GetLeft(el) : Canvas.GetTop(el);
            if (double.IsNaN(v)) return fallback;
            return (int)Math.Round(v);
        }

        private static int ReadSize(FrameworkElement el, bool width, int fallback)
        {
            double explicitValue = width ? el.Width : el.Height;
            double actual = width ? el.ActualWidth : el.ActualHeight;
            double v = !double.IsNaN(explicitValue) && explicitValue > 0 ? explicitValue : actual;
            if (double.IsNaN(v) || v <= 0) return fallback;
            return (int)Math.Round(v);
        }

        private static string ReadColor(FrameworkElement el, bool back)
        {
            Brush brush = null;
            var control = el as System.Windows.Controls.Control;
            if (control != null) brush = back ? control.Background : control.Foreground;
            if (brush == null)
            {
                var panel = el as Panel;
                if (panel != null && back) brush = panel.Background;
            }
            if (brush == null)
            {
                var border = el as Border;
                if (border != null && back) brush = border.Background;
            }
            if (brush == null)
            {
                var block = el as TextBlock;
                if (block != null) brush = back ? block.Background : block.Foreground;
            }
            var solid = brush as SolidColorBrush;
            if (solid != null) return solid.Color.ToString(CultureInfo.InvariantCulture);
            return StoredAs(el, back ? "backcolor" : "forecolor", string.Empty);
        }

        private static int ReadFontSize(FrameworkElement el, int fallback)
        {
            var control = el as System.Windows.Controls.Control;
            if (control != null) return (int)Math.Round(control.FontSize);
            var block = el as TextBlock;
            if (block != null) return (int)Math.Round(block.FontSize);
            return fallback;
        }

        private static bool ReadFontBold(FrameworkElement el, bool fallback)
        {
            FontWeight weight = FontWeights.Normal;
            var control = el as System.Windows.Controls.Control;
            if (control != null) weight = control.FontWeight;
            else
            {
                var block = el as TextBlock;
                if (block == null) return fallback;
                weight = block.FontWeight;
            }
            return weight.ToOpenTypeWeight() >= 600;
        }

        private static bool ReadFontItalic(FrameworkElement el, bool fallback)
        {
            FontStyle style = FontStyles.Normal;
            var control = el as System.Windows.Controls.Control;
            if (control != null) style = control.FontStyle;
            else
            {
                var block = el as TextBlock;
                if (block == null) return fallback;
                style = block.FontStyle;
            }
            return style == FontStyles.Italic || style == FontStyles.Oblique;
        }

        private static bool ReadFontDecor(FrameworkElement el, bool underline, bool fallback)
        {
            var block = el as TextBlock;
            if (block == null || block.TextDecorations == null) return fallback;
            foreach (TextDecoration decor in block.TextDecorations)
                if (decor.Location == (underline ? TextDecorationLocation.Underline : TextDecorationLocation.Strikethrough)) return true;
            return false;
        }

        private static string ReadFontFamily(FrameworkElement el, string fallback)
        {
            var control = el as System.Windows.Controls.Control;
            if (control != null && control.FontFamily != null) return control.FontFamily.Source ?? fallback;
            var block = el as TextBlock;
            if (block != null && block.FontFamily != null) return block.FontFamily.Source ?? fallback;
            return fallback;
        }

        private static bool ReadReadOnly(FrameworkElement el, bool fallback)
        {
            var box = el as System.Windows.Controls.Primitives.TextBoxBase;
            return box != null ? box.IsReadOnly : fallback;
        }

        private static int ReadTextLimit(FrameworkElement el, int fallback)
        {
            var box = el as TextBox;
            return box != null ? box.MaxLength : fallback;
        }

        private static List<string> ReadList(FrameworkElement el)
        {
            var combo = el as ComboBox;
            if (combo != null)
            {
                var items = new List<string>();
                foreach (object item in combo.Items) items.Add(ItemText(item));
                return items;
            }
            var list = el as ListBox;
            if (list != null)
            {
                var items = new List<string>();
                foreach (object item in list.Items) items.Add(ItemText(item));
                return items;
            }
            object stored;
            if (TryStored(el, "list", out stored)) return AsList(stored);
            return new List<string>();
        }

        private static int ReadRangeInt(FrameworkElement el, string which, int fallback)
        {
            var range = el as RangeBase;
            if (range != null)
            {
                double v;
                switch (which)
                {
                    case "min": v = range.Minimum; break;
                    case "max": v = range.Maximum; break;
                    case "large": v = range.LargeChange; break;
                    case "small": v = range.SmallChange; break;
                    default: return fallback;
                }
                return (int)Math.Round(v);
            }
            return fallback;
        }

        private static string ReadToolTip(FrameworkElement el, string fallback)
        {
            object tip = ToolTipService.GetToolTip(el);
            if (tip != null)
            {
                string s = tip as string;
                if (s != null) return s;
                var control = tip as ContentControl;
                if (control != null && control.Content != null) return Convert.ToString(control.Content, CultureInfo.InvariantCulture) ?? fallback;
            }
            return fallback;
        }

        // ---------------- Set ----------------

        internal static bool TrySet(FdclFormHost host, string key, FrameworkElement el, string prop, object raw)
        {
            if (el == null || string.IsNullOrEmpty(prop)) return false;
            Kind kind;
            if (!Kinds.TryGetValue(prop, out kind)) return false;
            string text = AsText(raw);
            string lower = prop.ToLowerInvariant();
            switch (lower)
            {
                case "text":
                    return SetDisplayText(host, key, el, text, false);
                case "caption":
                    return SetDisplayText(host, key, el, text, true);
                case "value":
                {
                    object v = raw is IList<string> ? (object)text : raw;
                    if (v is bool) v = (bool)v ? "1" : "0";
                    if (host == null) return false;
                    host.WriteValue(key, v);
                    return true;
                }
                case "enabled":
                    if (host == null) { el.IsEnabled = AsBool(raw); return true; }
                    host.SetEnabled(key, AsBool(raw));
                    return true;
                case "visible":
                    if (host == null) { el.Visibility = AsBool(raw) ? Visibility.Visible : Visibility.Collapsed; return true; }
                    host.SetVisible(key, AsBool(raw));
                    return true;
                case "left":
                {
                    double d;
                    if (!TryDouble(raw, out d)) return false;
                    Canvas.SetLeft(el, d);
                    Store(el, prop, (int)Math.Round(d));
                    return true;
                }
                case "top":
                {
                    double d;
                    if (!TryDouble(raw, out d)) return false;
                    Canvas.SetTop(el, d);
                    Store(el, prop, (int)Math.Round(d));
                    return true;
                }
                case "width":
                {
                    double d;
                    if (!TryDouble(raw, out d) || d < 0) return false;
                    el.Width = d;
                    Store(el, prop, (int)Math.Round(d));
                    return true;
                }
                case "height":
                {
                    double d;
                    if (!TryDouble(raw, out d) || d < 0) return false;
                    el.Height = d;
                    Store(el, prop, (int)Math.Round(d));
                    return true;
                }
                case "backcolor":
                    if (host == null || string.IsNullOrEmpty(text) || FdclUiBuilder.ParseBrush(text) == null) return false;
                    host.SetBackColor(key, text);
                    Store(el, prop, text);
                    return true;
                case "forecolor":
                    if (host == null || string.IsNullOrEmpty(text) || FdclUiBuilder.ParseBrush(text) == null) return false;
                    host.SetForeColor(key, text);
                    Store(el, prop, text);
                    return true;
                case "fontsize":
                {
                    double d;
                    if (!TryDouble(raw, out d) || d <= 0) return false;
                    ApplyFontSize(el, d);
                    Store(el, prop, (int)Math.Round(d));
                    return true;
                }
                case "fontbold":
                {
                    bool on = AsBool(raw);
                    ApplyFontBold(el, on);
                    Store(el, prop, on);
                    return true;
                }
                case "fontitalic":
                {
                    bool on = AsBool(raw);
                    ApplyFontItalic(el, on);
                    Store(el, prop, on);
                    return true;
                }
                case "fontunderline":
                {
                    bool on = AsBool(raw);
                    ApplyFontDecor(el, on, true);
                    Store(el, prop, on);
                    return true;
                }
                case "fontstrikeout":
                {
                    bool on = AsBool(raw);
                    ApplyFontDecor(el, on, false);
                    Store(el, prop, on);
                    return true;
                }
                case "font":
                    ApplyFontFamily(el, text);
                    Store(el, prop, text);
                    return true;
                case "readonly":
                {
                    bool on = AsBool(raw);
                    var box = el as System.Windows.Controls.Primitives.TextBoxBase;
                    if (box != null) box.IsReadOnly = on;
                    Store(el, prop, on);
                    return true;
                }
                case "istabstop":
                {
                    bool on = AsBool(raw);
                    el.Focusable = on;
                    Store(el, prop, on);
                    return true;
                }
                case "textlimit":
                {
                    int n;
                    if (!TryInt(raw, out n) || n < 0) return false;
                    var box = el as TextBox;
                    if (box != null) box.MaxLength = n;
                    Store(el, prop, n);
                    return true;
                }
                case "list":
                {
                    List<string> items = AsList(raw);
                    var combo = el as ComboBox;
                    var list = el as ListBox;
                    if (combo != null || list != null)
                    {
                        int index = combo != null ? combo.SelectedIndex : list.SelectedIndex;
                        if (host != null) host.SetItems(key, items, index);
                    }
                    Store(el, prop, new List<string>(items));
                    return true;
                }
                case "currentselection":
                {
                    int index;
                    if (!TryInt(raw, out index)) return false;
                    var combo = el as ComboBox;
                    if (combo != null)
                    {
                        combo.SelectedIndex = index >= 0 && index < combo.Items.Count ? index : -1;
                        Store(el, prop, index);
                        return true;
                    }
                    var list = el as ListBox;
                    if (list != null)
                    {
                        list.SelectedIndex = index >= 0 && index < list.Items.Count ? index : -1;
                        Store(el, prop, index);
                        return true;
                    }
                    Store(el, prop, index);
                    return true;
                }
                case "minvalue":
                    return SetRange(el, prop, "min", raw);
                case "maxvalue":
                    return SetRange(el, prop, "max", raw);
                case "largechange":
                    return SetRange(el, prop, "large", raw);
                case "smallchange":
                    return SetRange(el, prop, "small", raw);
                case "tickfrequency":
                {
                    int n;
                    if (!TryInt(raw, out n) || n < 0) return false;
                    var slider = el as Slider;
                    if (slider != null) slider.TickFrequency = n;
                    Store(el, prop, n);
                    return true;
                }
                case "tooltip":
                case "tooltipmaintext":
                    try { ToolTipService.SetToolTip(el, text); } catch { }
                    Store(el, prop, text);
                    return true;
            }
            return StoreByKind(el, prop, raw, kind);
        }

        private static bool StoreByKind(FrameworkElement el, string prop, object raw, Kind kind)
        {
            switch (kind)
            {
                case Kind.Bool:
                    Store(el, prop, AsBool(raw));
                    return true;
                case Kind.Int:
                case Kind.Picture:
                {
                    int i;
                    if (!TryInt(raw, out i)) return false;
                    Store(el, prop, i);
                    return true;
                }
                case Kind.Float:
                {
                    double d;
                    if (!TryDouble(raw, out d)) return false;
                    Store(el, prop, d);
                    return true;
                }
                case Kind.List:
                    Store(el, prop, AsList(raw));
                    return true;
                default:
                    Store(el, prop, AsText(raw));
                    return true;
            }
        }

        private static bool SetDisplayText(FdclFormHost host, string key, FrameworkElement el, string text, bool captionOnly)
        {
            if (!captionOnly)
            {
                if (el is TextBox || el is PasswordBox || el is System.Windows.Controls.RichTextBox)
                {
                    if (host != null) host.WriteValue(key, text);
                    return true;
                }
                var combo = el as ComboBox;
                if (combo != null)
                {
                    for (int i = 0; i < combo.Items.Count; i++)
                    {
                        if (string.Equals(ItemText(combo.Items[i]), text, StringComparison.OrdinalIgnoreCase))
                        {
                            combo.SelectedIndex = i;
                            return true;
                        }
                    }
                    if (combo.IsEditable) combo.Text = text;
                    return true;
                }
            }

            var block = el as TextBlock;
            if (block != null)
            {
                block.Text = text;
                return true;
            }
            var content = el as ContentControl;
            if (content != null)
            {
                var inner = content.Content as TextBlock;
                if (inner != null) { inner.Text = text; return true; }
                if (content.Content == null || content.Content is string)
                {
                    content.Content = text;
                    return true;
                }
                // 图片按钮 / 容器类内容：不改布局，只保存 caption 供 GetCaption 回读
                Store(el, "caption", text);
                return true;
            }
            if (el is TextBox || el is PasswordBox || el is System.Windows.Controls.RichTextBox)
            {
                // 输入框没有独立 caption，写回状态袋即可，不覆盖用户输入
                Store(el, "caption", text);
                return true;
            }
            if (host != null) host.WriteValue(key, text);
            return true;
        }

        private static void ApplyFontSize(FrameworkElement el, double size)
        {
            var control = el as System.Windows.Controls.Control;
            if (control != null) { control.FontSize = size; return; }
            var block = el as TextBlock;
            if (block != null) block.FontSize = size;
        }

        private static void ApplyFontBold(FrameworkElement el, bool on)
        {
            FontWeight weight = on ? FontWeights.Bold : FontWeights.Normal;
            var control = el as System.Windows.Controls.Control;
            if (control != null) { control.FontWeight = weight; return; }
            var block = el as TextBlock;
            if (block != null) block.FontWeight = weight;
        }

        private static void ApplyFontItalic(FrameworkElement el, bool on)
        {
            FontStyle style = on ? FontStyles.Italic : FontStyles.Normal;
            var control = el as System.Windows.Controls.Control;
            if (control != null) { control.FontStyle = style; return; }
            var block = el as TextBlock;
            if (block != null) block.FontStyle = style;
        }

        private static void ApplyFontDecor(FrameworkElement el, bool on, bool underline)
        {
            var block = el as TextBlock;
            if (block == null) return;
            var decorations = new TextDecorationCollection();
            if (block.TextDecorations != null)
            {
                foreach (TextDecoration decor in block.TextDecorations)
                {
                    bool same = decor.Location == (underline ? TextDecorationLocation.Underline : TextDecorationLocation.Strikethrough);
                    if (!same) decorations.Add(decor);
                }
            }
            if (on) decorations.Add(underline ? TextDecorations.Underline[0] : TextDecorations.Strikethrough[0]);
            block.TextDecorations = decorations;
        }

        private static void ApplyFontFamily(FrameworkElement el, string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            FontFamily family;
            try { family = new FontFamily(name); }
            catch { return; }
            var control = el as System.Windows.Controls.Control;
            if (control != null) { control.FontFamily = family; return; }
            var block = el as TextBlock;
            if (block != null) block.FontFamily = family;
        }

        private static bool SetRange(FrameworkElement el, string prop, string which, object raw)
        {
            int n;
            if (!TryInt(raw, out n)) return false;
            var range = el as RangeBase;
            if (range != null)
            {
                switch (which)
                {
                    case "min": range.Minimum = n; break;
                    case "max": range.Maximum = n; break;
                    case "large": range.LargeChange = Math.Max(0, n); break;
                    case "small": range.SmallChange = Math.Max(0, n); break;
                }
            }
            Store(el, prop, n);
            return true;
        }
    }
}
