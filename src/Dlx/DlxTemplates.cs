using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Xml.Linq;

namespace FreePressIde.Dlx
{
    /// <summary>工具箱里的一个块类型（来自真实 NX 对话框抽取的模板）。</summary>
    public sealed class DlxBlockTemplate
    {
        public string Class;
        public string Presentation;
        public string DisplayName;
        public string Category;
        /// <summary>新建块时 ID 前缀，例如 text、group、sel。</summary>
        public string IdPrefix;
        public string NxVersion;
        internal XElement ItemTemplate;
    }

    /// <summary>
    /// 块模板库：从 NX 安装目录里的 1000+ 个真实 .dlx 按 class 抽出的最小样本，
    /// 新建块时整块克隆，属性表与 NX 自己写出的一模一样（不自造属性）。
    /// </summary>
    public static class DlxTemplateCatalog
    {
        private static List<DlxBlockTemplate> _all;
        private static readonly object Gate = new object();

        public static IList<DlxBlockTemplate> All
        {
            get
            {
                EnsureLoaded();
                return _all;
            }
        }

        /// <summary>
        /// 工具箱里的分类顺序：按"搭界面时的常用顺序"排，不按字母/出现顺序。
        /// 之前直接取 Distinct()，结果工具箱第一屏是"表格"，容器排到第三屏 —— 找组和选项卡要翻半天。
        /// </summary>
        private static readonly string[] CategoryOrder =
        {
            "容器", "显示", "输入", "选择", "表格", "尺寸", "其他"
        };

        public static IEnumerable<string> Categories
        {
            get
            {
                List<string> all = All.Select(t => t.Category).Distinct().ToList();
                return all
                    .OrderBy(c =>
                    {
                        int i = Array.IndexOf(CategoryOrder, c);
                        return i < 0 ? CategoryOrder.Length : i;
                    })
                    .ThenBy(c => c)
                    .ToList();
            }
        }

        public static DlxBlockTemplate Find(string classNameOrType)
        {
            if (string.IsNullOrEmpty(classNameOrType))
            {
                return null;
            }
            return All.FirstOrDefault(t =>
                string.Equals(t.Class, classNameOrType, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.Presentation, classNameOrType, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.DisplayName, classNameOrType, StringComparison.OrdinalIgnoreCase));
        }

        private static void EnsureLoaded()
        {
            if (_all != null)
            {
                return;
            }
            lock (Gate)
            {
                if (_all != null)
                {
                    return;
                }
                List<DlxBlockTemplate> list = new List<DlxBlockTemplate>();
                XDocument doc = LoadResource();
                if (doc != null && doc.Root != null)
                {
                    foreach (XElement t in doc.Root.Elements().Where(e => e.Name.LocalName == "Template"))
                    {
                        XElement item = t.Elements().FirstOrDefault(e => e.Name.LocalName == "item");
                        if (item == null)
                        {
                            continue;
                        }
                        string cls = (string)t.Attribute("class") ?? (string)item.Attribute("class") ?? string.Empty;
                        DlxBlockTemplate meta = Describe(cls, (string)t.Attribute("presentation"));
                        meta.NxVersion = (string)t.Attribute("nx") ?? string.Empty;
                        meta.ItemTemplate = item;
                        list.Add(meta);
                    }
                }
                _all = list.OrderBy(t => t.Category).ThenBy(t => t.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
            }
        }

        private static XDocument LoadResource()
        {
            Assembly asm = typeof(DlxTemplateCatalog).Assembly;
            string name = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("dlx-blocks.xml", StringComparison.OrdinalIgnoreCase));
            if (name == null)
            {
                return null;
            }
            using (Stream s = asm.GetManifestResourceStream(name))
            {
                if (s == null)
                {
                    return null;
                }
                using (StreamReader reader = new StreamReader(s, Encoding.UTF8))
                {
                    return XDocument.Parse(reader.ReadToEnd());
                }
            }
        }

        /// <summary>新建一个块：克隆模板 → 换 ID / API 名 → 给个能看的默认标题。</summary>
        public static DlxBlock Instantiate(DlxDocument document, DlxBlockTemplate template, DlxBlock parent)
        {
            if (document == null || template == null || template.ItemTemplate == null)
            {
                return null;
            }
            XElement item = new XElement(template.ItemTemplate);
            DlxBlock block = new DlxBlock(item, document);
            string id = document.NewId(template.IdPrefix);
            block.Id = id;
            block.ApiName = id;
            SetDefaultLabel(block, template);
            return block;
        }

        private static void SetDefaultLabel(DlxBlock block, DlxBlockTemplate template)
        {
            DlxProperty label = block.Property("Label");
            if (label != null && (string.IsNullOrEmpty(label.RawValue) || label.RawValue == template.Presentation))
            {
                label.RawValue = template.DisplayName;
            }
            DlxProperty title = block.Property("Title");
            if (title != null && (string.IsNullOrEmpty(title.RawValue) || title.RawValue == "No Title"))
            {
                title.RawValue = template.DisplayName;
            }
        }

        // ── 类型元数据：中文名 / 分类 / ID 前缀 ───────────────────────────────
        private static readonly Dictionary<string, string[]> Meta =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                // class, 中文名, 分类, ID 前缀
                { "UGS::UICOMP_group",              new[] { "组", "容器", "group" } },
                { "UGS::UICOMP_tabs",               new[] { "选项卡", "容器", "tabs" } },
                { "UGS::UI::Comp::ScrolledWindow",  new[] { "滚动窗口", "容器", "scroll" } },
                { "UGS::UI::Comp::DrawingArea",     new[] { "绘图区", "容器", "draw" } },
                { "UGS::UI::Comp::Wizard",          new[] { "向导", "容器", "wizard" } },
                { "UGS::UI::Comp::WizardGroup",     new[] { "向导页", "容器", "wizardPage" } },
                { "UGS::UI::Comp::TableLayout",     new[] { "表格布局", "容器", "table" } },
                { "UGS::UI::Comp::Explorer",        new[] { "浏览器", "容器", "explorer" } },

                { "UICOMP_label",                   new[] { "标签 / 位图", "显示", "label" } },
                { "UICOMP_separator",               new[] { "分隔线", "显示", "separator" } },

                { "UICOMP_string",                  new[] { "字符串", "输入", "text" } },
                { "UICOMP_multiline_string",        new[] { "多行文本", "输入", "memo" } },
                { "UICOMP_integer",                 new[] { "整数", "输入", "int" } },
                { "UICOMP_double",                  new[] { "实数", "输入", "double" } },
                { "UICOMP_expression",              new[] { "表达式", "输入", "expr" } },
                { "UGS::ExpKfUI::SelectExpression", new[] { "选择表达式", "输入", "exprSel" } },
                { "UICOMP_list_box",                new[] { "列表框", "输入", "list" } },
                { "UICOMP_list",                    new[] { "集合列表", "输入", "setList" } },
                { "UICOMP_enum",                    new[] { "枚举下拉", "输入", "enum" } },
                { "UICOMP_toggle",                  new[] { "开关", "输入", "toggle" } },
                { "UICOMP_button",                  new[] { "操作按钮", "输入", "button" } },
                { "UGS::UI::Comp::NativeFileBrowser",   new[] { "文件选择", "输入", "file" } },
                { "UGS::UI::Comp::NativeFolderBrowser", new[] { "文件夹选择", "输入", "folder" } },
                { "UGS::UI::Comp::ColorPicker",     new[] { "对象颜色", "输入", "color" } },
                { "UGS::UI::Comp::RGBColorPicker",  new[] { "RGB 颜色", "输入", "rgb" } },
                { "UGS::UI::Comp::LineFont",        new[] { "线型", "输入", "lineFont" } },
                { "UGS::UI::Comp::LineWidth",       new[] { "线宽", "输入", "lineWidth" } },
                { "UGS::UI::Comp::OrientXpress",    new[] { "方位快捷", "输入", "orient" } },
                { "UGS::UI::Comp::CursorLocation",  new[] { "光标位置", "输入", "location" } },

                { "UICOMP_selection",               new[] { "选择对象", "选择", "sel" } },
                { "UICOMP_edge_select",             new[] { "曲线收集器", "选择", "curve" } },
                { "UICOMP_face_select",             new[] { "面收集器", "选择", "face" } },
                { "UGS::UI::Comp::BodySelect",      new[] { "体收集器", "选择", "body" } },
                { "UICOMP_select_feature",          new[] { "选择特征", "选择", "feature" } },
                { "UGS::UI::Comp::FacetSelect",     new[] { "小平面区域", "选择", "facet" } },
                { "UICOMP_point",                   new[] { "指定点", "选择", "point" } },
                { "UGS::UI::Comp::SuperPoint",      new[] { "超级点", "选择", "superPoint" } },
                { "UICOMP_vector",                  new[] { "指定矢量", "选择", "vector" } },
                { "UICOMP_axis",                    new[] { "指定轴", "选择", "axis" } },
                { "UICOMP_plane",                   new[] { "指定平面", "选择", "plane" } },
                { "UICOMP_coord_system",            new[] { "指定坐标系", "选择", "csys" } },
                { "UICOMP_manip",                   new[] { "指定方位", "选择", "manip" } },
                { "UICOMP_direction",               new[] { "反向", "选择", "reverse" } },
                { "UICOMP_section",                 new[] { "剖切", "选择", "section" } },
                { "UICOMP_super_section",           new[] { "超级剖切", "选择", "superSection" } },
                { "UGS::CaeUI::SelectElements",     new[] { "选择单元", "选择", "element" } },
                { "UGS::CaeUI::SelectNodes",        new[] { "选择节点", "选择", "node" } },
                { "UGS::GatewayUI::SelectPart",     new[] { "从列表选择部件", "选择", "part" } },

                { "UICOMP_tree_control",            new[] { "树列表", "表格", "tree" } },
                { "UGS::UI::Comp::IntegerTable",    new[] { "整数表格", "表格", "intTable" } },
                { "UGS::UI::Comp::DoubleTable",     new[] { "实数表格", "表格", "dblTable" } },

                { "UICOMP_linear_dim",              new[] { "线性尺寸", "尺寸", "linDim" } },
                { "UICOMP_angular_dim",             new[] { "角度尺寸", "尺寸", "angDim" } },
                { "UICOMP_radius_dim",              new[] { "半径尺寸", "尺寸", "radDim" } },
                { "UICOMP_on_path_dim",             new[] { "路径尺寸", "尺寸", "pathDim" } },
            };

        private static DlxBlockTemplate Describe(string cls, string presentation)
        {
            DlxBlockTemplate t = new DlxBlockTemplate
            {
                Class = cls,
                Presentation = presentation ?? cls
            };
            string[] meta;
            if (Meta.TryGetValue(cls, out meta))
            {
                t.DisplayName = meta[0];
                t.Category = meta[1];
                t.IdPrefix = meta[2];
            }
            else
            {
                t.DisplayName = t.Presentation;
                t.Category = "其他";
                t.IdPrefix = "block";
            }
            return t;
        }
    }
}
