using System;
using System.Collections.Generic;
using System.Linq;

namespace FreePressIde.Dcl
{
    /// <summary>工具箱里的一个 DCL 瓦片种类。</summary>
    public sealed class DclTileKind
    {
        public string Type = string.Empty;
        public string Display = string.Empty;
        public string Category = string.Empty;
        public bool IsContainer;
        public string Hint = string.Empty;

        public override string ToString()
        {
            return Display + "   :" + Type;
        }
    }

    /// <summary>
    /// DCL 控件目录 + 默认属性模板。
    ///
    /// 这里刻意把"新建一个瓦片长什么样"集中在一处：设计器双击工具箱、
    /// 从源码解析出缺失定义、AI 工具按要求造 DCL，都调同一个工厂方法。
    /// </summary>
    public static class DclTileTypes
    {
        public static readonly string[] Categories = new string[]
        {
            "容器", "输入", "选择", "按钮", "文本与装饰", "复合", "全部"
        };

        private static readonly List<DclTileKind> _all = Build();

        public static IList<DclTileKind> All
        {
            get { return _all; }
        }

        private static List<DclTileKind> Build()
        {
            return new List<DclTileKind>
            {
                Kind("dialog", "对话框 dialog", "容器", true, "顶层窗口，一个 .dcl 可放多个"),
                Kind("row", "行 row", "容器", true, "水平排列子控件"),
                Kind("column", "列 column", "容器", true, "垂直排列子控件"),
                Kind("boxed_row", "分组行 boxed_row", "容器", true, "带标题的水平分组"),
                Kind("boxed_column", "分组列 boxed_column", "容器", true, "带标题的垂直分组"),
                Kind("radio_row", "单选行 radio_row", "容器", true, "水平互斥单选组"),
                Kind("radio_column", "单选列 radio_column", "容器", true, "垂直互斥单选组"),
                Kind("boxed_radio_row", "分组单选行", "容器", true, "带标题的水平单选组"),
                Kind("boxed_radio_column", "分组单选列", "容器", true, "带标题的垂直单选组"),

                Kind("edit_box", "编辑框 edit_box", "输入", false, "单行文本输入"),
                Kind("list_box", "列表框 list_box", "选择", false, "多行列表"),
                Kind("popup_list", "下拉框 popup_list", "选择", false, "下拉选择"),
                Kind("toggle", "复选框 toggle", "选择", false, "Boolean 开关"),
                Kind("radio_button", "单选钮 radio_button", "选择", false, "配合 radio_row/column"),
                Kind("slider", "滑块 slider", "选择", false, "数值区间"),

                Kind("button", "按钮 button", "按钮", false, "普通按钮，action_tile 响应"),
                Kind("image_button", "图像按钮 image_button", "按钮", false, "带图形的按钮（常用于拾取）"),

                Kind("text", "文本 text", "文本与装饰", false, "静态文字"),
                Kind("paragraph", "段落 paragraph", "文本与装饰", false, "多行说明文字"),
                Kind("concatenate", "拼接 concatenate", "文本与装饰", true, "文字与控件混排"),
                Kind("image", "图像 image", "文本与装饰", false, "矢量图形区域"),
                Kind("spacer", "间隔 spacer", "文本与装饰", false, "占位空白"),
                Kind("spacer_0", "间隔 spacer_0", "文本与装饰", false, "零宽占位"),
                Kind("spacer_1", "间隔 spacer_1", "文本与装饰", false, "弹性占位"),
                Kind("errtile", "错误行 errtile", "文本与装饰", false, "对话框底部错误提示区"),

                Kind("ok_only", "确定 ok_only", "复合", false, "只有确定按钮"),
                Kind("ok_cancel", "确定/取消 ok_cancel", "复合", false, "标准确定取消"),
                Kind("ok_cancel_help", "确定/取消/帮助", "复合", false, "带帮助按钮的三键"),
                Kind("ok_cancel_ertile", "确定/取消/错误行", "复合", false, "带错误行的三件套")
            };
        }

        private static DclTileKind Kind(string type, string display, string category, bool container, string hint)
        {
            return new DclTileKind
            {
                Type = type,
                Display = display,
                Category = category,
                IsContainer = container,
                Hint = hint
            };
        }

        public static IList<DclTileKind> ByCategory(string category)
        {
            if (string.IsNullOrEmpty(category) || category == "全部")
            {
                return _all;
            }
            return _all.Where(k => k.Category == category).ToList();
        }

        public static DclTileKind Find(string type)
        {
            for (int i = 0; i < _all.Count; i++)
            {
                if (string.Equals(_all[i].Type, type, StringComparison.OrdinalIgnoreCase))
                {
                    return _all[i];
                }
            }
            return null;
        }

        public static bool IsContainer(string type)
        {
            DclTileKind kind = Find(type);
            if (kind != null)
            {
                return kind.IsContainer;
            }
            // 未知类型：名字里带 row/column 的按容器处理，其余按叶子
            return !string.IsNullOrEmpty(type)
                && (type.IndexOf("row", StringComparison.OrdinalIgnoreCase) >= 0
                    || type.IndexOf("column", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public static bool IsBoxed(string type)
        {
            return !string.IsNullOrEmpty(type)
                && type.StartsWith("boxed", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsRadioGroup(string type)
        {
            return !string.IsNullOrEmpty(type)
                && type.IndexOf("radio", StringComparison.OrdinalIgnoreCase) >= 0
                && IsContainer(type);
        }

        /// <summary>按类型造一个带合理默认属性的瓦片（键名自动加序号，避免 key 冲突）。</summary>
        public static DclTile Create(string type, int index)
        {
            string suffix = (index <= 0 ? 1 : index).ToString();
            DclTile tile = new DclTile(type);
            switch ((type ?? string.Empty).ToLowerInvariant())
            {
                case "dialog":
                    tile.Set("label", "对话框标题", true);
                    tile.Children.Add(Create("row", 1));
                    tile.Children[tile.Children.Count - 1].Children.Add(CreateButton("accept", "确定", true));
                    tile.Children[tile.Children.Count - 1].Children.Add(CreateButton("cancel", "取消", false));
                    break;
                case "boxed_column":
                case "boxed_row":
                case "boxed_radio_column":
                case "boxed_radio_row":
                    tile.Set("label", "分组" + suffix, true);
                    break;
                case "edit_box":
                    tile.Set("key", "eb" + suffix, true);
                    tile.Set("edit_width", "20", false);
                    break;
                case "text":
                    tile.Set("label", "文本" + suffix, true);
                    break;
                case "paragraph":
                    tile.Set("value", "在这里填写说明文字。", true);
                    tile.Set("width", "40", false);
                    break;
                case "button":
                    tile.Set("key", "btn" + suffix, true);
                    tile.Set("label", "按钮" + suffix, true);
                    break;
                case "toggle":
                    tile.Set("key", "tg" + suffix, true);
                    tile.Set("label", "选项" + suffix, true);
                    break;
                case "radio_button":
                    tile.Set("key", "rb" + suffix, true);
                    tile.Set("label", "单选" + suffix, true);
                    break;
                case "list_box":
                    tile.Set("key", "lb" + suffix, true);
                    tile.Set("width", "24", false);
                    tile.Set("height", "4", false);
                    break;
                case "popup_list":
                    tile.Set("key", "pl" + suffix, true);
                    tile.Set("edit_width", "16", false);
                    break;
                case "image_button":
                    tile.Set("key", "ib" + suffix, true);
                    tile.Set("width", "8", false);
                    tile.Set("height", "4", false);
                    break;
                case "slider":
                    tile.Set("key", "sl" + suffix, true);
                    tile.Set("min_value", "0", false);
                    tile.Set("max_value", "100", false);
                    tile.Set("value", "50", true);
                    tile.Set("width", "24", false);
                    break;
                case "image":
                case "errtile":
                case "spacer_0":
                case "spacer_1":
                case "ok_only":
                case "ok_cancel":
                case "ok_cancel_help":
                case "ok_cancel_ertile":
                    break;
                case "spacer":
                    tile.Set("width", "1", false);
                    tile.Set("height", "1", false);
                    break;
                case "concatenate":
                    DclTile part = new DclTile("text_part");
                    part.Set("value", "文字", true);
                    tile.Children.Add(part);
                    break;
                default:
                    // row / column / radio_row / radio_column：空的容器
                    break;
            }
            return tile;
        }

        private static DclTile CreateButton(string key, string label, bool isDefault)
        {
            DclTile button = new DclTile("button");
            button.Set("key", key, true);
            button.Set("label", label, true);
            if (isDefault)
            {
                button.Set("is_default", "true", false);
            }
            else
            {
                button.Set("is_cancel", "true", false);
            }
            return button;
        }

        /// <summary>新建文档时用的示例对话框（模仿 AutoCAD 经典布局，方便一眼看懂结构）。</summary>
        public static string DemoSource()
        {
            return
                "sample_dialog : dialog {\n" +
                "  label = \"FreePress 示例对话框\";\n" +
                "  : column {\n" +
                "    : boxed_column {\n" +
                "      label = \"参数\";\n" +
                "      : row {\n" +
                "        : text { label = \"名称:\"; }\n" +
                "        : edit_box { key = \"name\"; edit_width = 24; }\n" +
                "      }\n" +
                "      : row {\n" +
                "        : text { label = \"比例:\"; }\n" +
                "        : edit_box { key = \"scale\"; edit_width = 10; value = \"1.0\"; }\n" +
                "        : toggle { key = \"bylayer\"; label = \"随层\"; }\n" +
                "      }\n" +
                "    }\n" +
                "    : boxed_radio_row {\n" +
                "      label = \"方式\";\n" +
                "      : radio_button { key = \"mode_new\"; label = \"新建\"; value = \"1\"; }\n" +
                "      : radio_button { key = \"mode_edit\"; label = \"修改\"; }\n" +
                "    }\n" +
                "    : row {\n" +
                "      : list_box { key = \"layers\"; width = 28; height = 5; }\n" +
                "      : button { key = \"pick\"; label = \"选物定图层\"; }\n" +
                "    }\n" +
                "    : errtile { }\n" +
                "    : ok_cancel { }\n" +
                "  }\n" +
                "}\n";
        }
    }

    /// <summary>内置的几套 DCL 骨架（新建时选，AI 工具 ide_dcl_new 也复用）。</summary>
    public static class DclTemplates
    {
        public sealed class Template
        {
            public string Name;
            public string Description;
            public string Source;
        }

        public static IList<Template> All()
        {
            return new List<Template>
            {
                new Template
                {
                    Name = "标准参数对话框",
                    Description = "标题 + 两组参数 + 单选 + 确定/取消",
                    Source = DclTileTypes.DemoSource()
                },
                new Template
                {
                    Name = "列表选择对话框",
                    Description = "列表框 + 过滤编辑框 + 确定/取消",
                    Source =
                        "list_dialog : dialog {\n" +
                        "  label = \"选择\";\n" +
                        "  : column {\n" +
                        "    : row {\n" +
                        "      : edit_box { key = \"filter\"; edit_width = 30; }\n" +
                        "      : button { key = \"search\"; label = \"过滤\"; }\n" +
                        "    }\n" +
                        "    : list_box { key = \"items\"; width = 40; height = 12; }\n" +
                        "    : ok_cancel { }\n" +
                        "  }\n" +
                        "}\n"
                },
                new Template
                {
                    Name = "空对话框",
                    Description = "只有一个确定按钮，从零搭",
                    Source =
                        "empty_dialog : dialog {\n" +
                        "  label = \"新对话框\";\n" +
                        "  : column {\n" +
                        "    : row { }\n" +
                        "    : ok_only { }\n" +
                        "  }\n" +
                        "}\n"
                }
            };
        }
    }
}
