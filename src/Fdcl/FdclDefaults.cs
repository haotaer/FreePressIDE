using System;
using System.Collections.Generic;
using System.Globalization;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// FDCL 专有属性（经典 DCL 里没有的那些）的默认值表。
    ///
    /// 原则：原版没有的参数一律有确定默认值，任何一处缺失都不会变成 NaN / 空串 / 无样式。
    ///   · 经典格式（dcl / xml / lsp-dcl / odcl-binary）→ 采用传统系统对话框观感（Classic 主题）
    ///   · FDCL 专有格式与 LISP 动态建界面 → 默认值等于当前主题（默认 Light）
    ///
    /// 表里同时登记「归类」，设计器添加属性、文档生成都读同一份数据，避免三处各写一套。
    /// </summary>
    public static class FdclDefaults
    {
        /// <summary>Classic 主题默认字体名（系统对话框常规字体）。</summary>
        public const string ClassicFontName = "MS Shell Dlg";

        /// <summary>Classic 主题默认字号（9pt，对应 lfHeight=-10）。</summary>
        public const double ClassicFontSize = 10;

        private sealed class Entry
        {
            public object Value;      // 缺省值（数字/字符串/布尔）
            public string Category;   // 设计器属性分类
            public string Note;       // 说明（原版对应关系）
        }

        private static readonly Dictionary<string, Entry> Table =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase)
        {
            { "accent",            new Entry { Value = "",        Category = "外观", Note = "强调色；空 = 跟随主题 Accent" } },
            { "variant",           new Entry { Value = "primary", Category = "外观", Note = "按钮层级；cancel/close 默认 secondary" } },
            { "corner_radius",     new Entry { Value = -1.0,      Category = "外观", Note = "圆角；-1 = 跟随主题 Radius（Classic 为 0）" } },
            { "padding",           new Entry { Value = "",        Category = "布局", Note = "内边距；空 = 跟随主题（输入框 8,3,8,3）" } },
            { "placeholder",       new Entry { Value = "",        Category = "外观", Note = "占位提示，原版无" } },
            { "placeholder_color", new Entry { Value = "",        Category = "外观", Note = "占位颜色，空 = 主题弱化色" } },
            { "shadow",            new Entry { Value = "0",       Category = "外观", Note = "投影，原版无" } },
            { "opacity",           new Entry { Value = 1.0,       Category = "外观", Note = "不透明度" } },
            { "font_size",         new Entry { Value = 0.0,       Category = "外观", Note = "0 = 跟随主题字号" } },
            { "font_weight",       new Entry { Value = "",        Category = "外观", Note = "空 = Normal；bold 加粗" } },
            { "theme",             new Entry { Value = "",        Category = "外观", Note = "空 = 跟随全局主题" } },
            { "resizable",         new Entry { Value = "0",       Category = "交互", Note = "原版表单默认固定大小" } },
            { "topmost",           new Entry { Value = "0",       Category = "交互", Note = "置顶" } },
            { "gap",               new Entry { Value = 6.0,       Category = "布局", Note = "流式布局间距（无坐标时）" } },
            { "anchor",            new Entry { Value = "",        Category = "布局", Note = "锚定 left/right/top/bottom，逗号分隔" } },
            { "columns",           new Entry { Value = "",        Category = "列表", Note = "列定义，用 | 分隔" } },
        };

        /// <summary>所有专有属性名（OrderBy 后用于设计器下拉）。</summary>
        public static IEnumerable<string> Names
        {
            get
            {
                var list = new List<string>(Table.Keys);
                list.Sort(StringComparer.OrdinalIgnoreCase);
                return list;
            }
        }

        public static bool IsProprietary(string name)
        {
            return !string.IsNullOrEmpty(name) && Table.ContainsKey(name);
        }

        public static string CategoryOf(string name)
        {
            Entry e;
            return name != null && Table.TryGetValue(name, out e) ? e.Category : "常用";
        }

        public static string NoteOf(string name)
        {
            Entry e;
            return name != null && Table.TryGetValue(name, out e) ? e.Note : null;
        }

        /// <summary>取字符串默认值。</summary>
        public static string GetText(string name, string fallback = "")
        {
            Entry e;
            if (!Table.TryGetValue(name ?? string.Empty, out e) || e.Value == null) return fallback;
            return Convert.ToString(e.Value, CultureInfo.InvariantCulture) ?? fallback;
        }

        /// <summary>取数字默认值。</summary>
        public static double GetReal(string name, double fallback = 0)
        {
            Entry e;
            if (!Table.TryGetValue(name ?? string.Empty, out e) || e.Value == null) return fallback;
            double d;
            return double.TryParse(Convert.ToString(e.Value, CultureInfo.InvariantCulture),
                                   NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : fallback;
        }

        /// <summary>来源是否为经典 DCL 格式（这类表单不套现代皮肤）。</summary>
        public static bool IsLegacyFormat(string format)
        {
            if (string.IsNullOrEmpty(format)) return false;
            switch (format.Trim().ToLowerInvariant())
            {
                case "dcl":
                case "xml":
                case "odcl":
                case "odcl-binary":
                case "lsp-dcl":
                case "lsp":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>按来源格式选主题：.dcl 文本保持 Classic（原版观感），.odcl 走运行时共享主题。</summary>
        public static FdclTheme ThemeFor(string format)
        {
            string f = (format ?? string.Empty).Trim().ToLowerInvariant();
            if (f == "odcl" || f == "odcl-binary" || f == "odcl-binary(decoded)")
            {
                FdclTheme shared = FdclSharedTheme.Get();
                return shared ?? FdclTheme.Classic();
            }
            return IsLegacyFormat(f) ? FdclTheme.Classic() : FdclTheme.Current;
        }

        /// <summary>给 LISP 查询的默认值清单：name=value。</summary>
        public static string[] Describe()
        {
            var lines = new List<string>();
            foreach (string name in Names)
            {
                Entry e = Table[name];
                lines.Add(name + "=" + Convert.ToString(e.Value, CultureInfo.InvariantCulture)
                          + "  [" + e.Category + "] " + e.Note);
            }
            return lines.ToArray();
        }
    }
}

