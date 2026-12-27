using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using FreePressIde.Dcl;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// ODCl 文件转换器：读取 ODCL 源码文件（.odcl / .lsp 内嵌 DCL / .dcl）
    /// 并转换为 Fdcl 文档模型。
    ///
    /// ODCl 文件格式可能是：
    ///   1. 标准 DCL 文本格式（与 AutoCAD DCL 兼容）
    ///   2. ODCL Studio 的 XML 格式（.odcl 扩展名）
    ///   3. ODCL 编译后的二进制格式（.odc.lsp / .odc）
    ///   4. LSP 文件中内嵌的 DCL 字符串（通过 (new_dialog) / (start_dialog) 识别）
    ///
    /// 对于编译后的二进制 ODCl 文件，只能读取其文本声明部分（ODCL 编译后的 .lsp
    /// 文件里包含一个 base64 编码的界面定义，这里只提取明文 DCL 片段）。
    /// </summary>
    public static class OdclConverter
    {
        /// <summary>
        /// 从文件读取并转换为 Fdcl 文档。
        /// 自动检测格式：.odcl → XML，.dcl → DCL 文本，其他 → 尝试 LSP 内嵌 DCL。
        /// </summary>
        public static FdclDocument ConvertFromFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return new FdclDocument { SourcePath = path };

            string ext = Path.GetExtension(path).ToLowerInvariant();
            string text = File.ReadAllText(path, DetectEncoding(path));

            if (ext == ".odcl" || ext == ".xml")
            {
                FdclDocument doc = ConvertFromXml(text);
                doc.SourcePath = path;
                return doc;
            }

            if (ext == ".dcl" || ext == ".lsp" || ext == ".lisp" || ext == ".mnl")
            {
                // .lsp 文件：尝试提取内嵌 DCL 字符串
                if (ext == ".lsp" || ext == ".lisp" || ext == ".mnl")
                {
                    string extracted = ExtractDclFromLsp(text);
                    if (!string.IsNullOrEmpty(extracted))
                        text = extracted;
                    else
                        return new FdclDocument { SourcePath = path };
                }
                FdclDocument doc = ConvertFromDcl(text);
                doc.SourcePath = path;
                return doc;
            }

            // 未知扩展名：尝试 DCL 格式
            FdclDocument fallback = ConvertFromDcl(text);
            fallback.SourcePath = path;
            return fallback;
        }

        /// <summary>
        /// 从 DCL 文本格式转换为 Fdcl 文档。
        /// 复用 DclParser 解析 DCL，然后将 DclTile 树映射为 FdclControl 树。
        /// </summary>
        public static FdclDocument ConvertFromDcl(string dclText)
        {
            FdclDocument doc = new FdclDocument();
            DclDocument dclDoc;
            string error;
            if (!DclParser.TryParse(dclText, out dclDoc, out error))
            {
                return doc;
            }
            foreach (DclTile dialog in dclDoc.Dialogs)
            {
                doc.Dialogs.Add(ConvertTile(dialog));
            }
            return doc;
        }

        /// <summary>
        /// 从 ODCL Studio 的 XML 格式（.odcl）转换为 Fdcl 文档。
        /// ODCL Studio 用 XML 描述界面，包含比标准 DCL 更多的属性。
        /// </summary>
        public static FdclDocument ConvertFromXml(string xmlText)
        {
            FdclDocument doc = new FdclDocument();
            try
            {
                XDocument xdoc = XDocument.Parse(xmlText);
                foreach (XElement el in xdoc.Descendants())
                {
                    string local = el.Name.LocalName;
                    if (string.Equals(local, "Dialog", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(local, "Form", StringComparison.OrdinalIgnoreCase))
                    {
                        doc.Dialogs.Add(ConvertXmlElement(el));
                    }
                }
            }
            catch { }
            return doc;
        }

        /// <summary>
        /// 从 LSP 源码中提取内嵌的 DCL 字符串。
        /// 常见写法：(setq dcl_temp (vl-filename-mktemp)) … (write-line "name : dialog {" dcl_file)
        /// 或者 (dcl:project-load) 调用 .odcl 文件。
        /// </summary>
        public static string ExtractDclFromLsp(string lspText)
        {
            if (string.IsNullOrEmpty(lspText)) return null;

            var sb = new StringBuilder();
            // 匹配 (write-line "..." ...) 模式中的字符串
            var regex = new Regex(@"write-line\s*\""([^\""]+)\""", RegexOptions.IgnoreCase);
            var matches = regex.Matches(lspText);
            foreach (Match m in matches)
            {
                string line = m.Groups[1].Value;
                // DCL 行通常含 : { } ; = 等 DCL 语法字符
                if (line.IndexOf(':') >= 0 || line.IndexOf('{') >= 0 ||
                    line.IndexOf('}') >= 0 || line.IndexOf(';') >= 0 ||
                    line.IndexOf('=') >= 0 || line.StartsWith("//") ||
                    line.Length == 0)
                {
                    sb.AppendLine(line);
                }
            }

            // 也匹配直接拼接的 DCL 字符串（strcat 后的片段）
            if (sb.Length == 0)
            {
                // 尝试找 dialog 关键字附近的文本
                int dialogIdx = lspText.IndexOf("dialog", StringComparison.OrdinalIgnoreCase);
                if (dialogIdx >= 0)
                {
                    // 从前 200 字符开始搜索 write-line 模式
                    int start = Math.Max(0, dialogIdx - 500);
                    string segment = lspText.Substring(start, Math.Min(2000, lspText.Length - start));
                    foreach (Match m in regex.Matches(segment))
                    {
                        sb.AppendLine(m.Groups[1].Value);
                    }
                }
            }
            return sb.Length > 0 ? sb.ToString() : null;
        }

        // --- DclTile → FdclControl ---

        private static FdclControl ConvertTile(DclTile tile)
        {
            FdclControl ctrl = new FdclControl(MapDclType(tile.Type))
            {
                Key = tile.Key ?? string.Empty,
                Name = tile.Name ?? string.Empty,
                Line = tile.Line
            };
            foreach (DclAttribute attr in tile.Attributes)
            {
                ctrl.Properties.Add(new FdclProperty(attr.Name, attr.Value, MapDclAttrCategory(attr.Name)));
            }
            foreach (DclTile child in tile.Children)
            {
                ctrl.Children.Add(ConvertTile(child));
            }
            return ctrl;
        }

        private static FdclControlType MapDclType(string dclType)
        {
            if (string.IsNullOrEmpty(dclType)) return FdclControlType.Label;
            switch (dclType.ToLowerInvariant())
            {
                case "dialog": return FdclControlType.Dialog;
                case "row": return FdclControlType.StackPanel;
                case "column": return FdclControlType.StackPanel;
                case "boxed_row": return FdclControlType.GroupBox;
                case "boxed_column": return FdclControlType.GroupBox;
                case "radio_row": return FdclControlType.StackPanel;
                case "radio_column": return FdclControlType.StackPanel;
                case "boxed_radio_row": return FdclControlType.GroupBox;
                case "boxed_radio_column": return FdclControlType.GroupBox;
                case "edit_box": return FdclControlType.TextBox;
                case "list_box": return FdclControlType.ListBox;
                case "popup_list": return FdclControlType.ComboBox;
                case "toggle": return FdclControlType.CheckBox;
                case "radio_button": return FdclControlType.RadioButton;
                case "slider": return FdclControlType.Slider;
                case "scrollbar":
                case "scroll_bar": return FdclControlType.ScrollBar;
                case "button": return FdclControlType.Button;
                case "image_button": return FdclControlType.ImageButton;
                case "text": return FdclControlType.Label;
                case "paragraph": return FdclControlType.TextBlock;
                case "image": return FdclControlType.Image;
                case "spacer":
                case "spacer_0":
                case "spacer_1": return FdclControlType.Spacer;
                case "errtile": return FdclControlType.Label;
                case "ok_only": return FdclControlType.OkOnly;
                case "ok_cancel": return FdclControlType.OkCancel;
                case "ok_cancel_help": return FdclControlType.OkCancelHelp;
                case "ok_cancel_ertile": return FdclControlType.OkCancelError;
                // ODCL 扩展类型
                case "tree": return FdclControlType.TreeView;
                case "tab_control": return FdclControlType.TabControl;
                case "tab_page": return FdclControlType.TabItem;
                case "grid": return FdclControlType.DataGrid;
                case "date_picker": return FdclControlType.DatePicker;
                case "numeric_box": return FdclControlType.NumericBox;
                case "rich_edit": return FdclControlType.RichTextBox;
                case "progress_bar": return FdclControlType.ProgressBar;
                case "group_box": return FdclControlType.GroupBox;
                case "color_picker": return FdclControlType.ColorPicker;
                case "file_picker": return FdclControlType.FilePicker;
                case "font_picker": return FdclControlType.FontPicker;
                case "link_label": return FdclControlType.Hyperlink;
                case "check_list": return FdclControlType.CheckedListBox;
                case "spin_button": return FdclControlType.NumericBox;
                case "list_view": return FdclControlType.ListView;
                case "property_grid": return FdclControlType.PropertyGrid;
                case "status_bar": return FdclControlType.StatusBar;
                case "tool_bar": return FdclControlType.ToolBar;
                default: return FdclControlType.Label;
            }
        }

        private static string MapDclAttrCategory(string name)
        {
            if (string.IsNullOrEmpty(name)) return "常用";
            switch (name.ToLowerInvariant())
            {
                case "width":
                case "height":
                case "edit_width":
                case "edit_height":
                case "aspect_ratio":
                case "fixed_width":
                case "fixed_height":
                case "children_alignment":
                case "alignment":
                    return "布局";
                case "label":
                case "value":
                case "key":
                    return "常用";
                case "is_enabled":
                case "is_active":
                case "visible":
                    return "交互";
                case "action":
                case "mnemonic":
                    return "事件";
                case "color":
                case "background_color":
                    return "外观";
                default:
                    return "常用";
            }
        }

        // --- XML → FdclControl ---

        private static FdclControl ConvertXmlElement(XElement el)
        {
            FdclControl ctrl = new FdclControl();
            // 从 XML 属性读类型名（兼容 Type / Class / ControlType）
            string typeName = el.Attribute("Type")?.Value ?? el.Attribute("type")?.Value
                           ?? el.Attribute("Class")?.Value ?? el.Attribute("ControlType")?.Value
                           ?? el.Name.LocalName;
            ctrl.Type = MapDclType(typeName);
            ctrl.Key = el.Attribute("Key")?.Value ?? el.Attribute("key")?.Value ?? string.Empty;
            ctrl.Name = el.Attribute("Name")?.Value ?? el.Attribute("name")?.Value ?? string.Empty;
            if (string.IsNullOrEmpty(ctrl.Name))
                ctrl.Name = el.Attribute("Caption")?.Value ?? string.Empty;
            // 从 XML 属性读所有属性
            foreach (XAttribute attr in el.Attributes())
            {
                string n = attr.Name.LocalName;
                if (IsMetaAttribute(n)) continue;
                ctrl.Properties.Add(new FdclProperty(n, attr.Value, MapDclAttrCategory(n)));
            }
            // 子元素：属性 / 控件包装容器 / 直接子控件
            foreach (XElement child in el.Elements())
            {
                string local = child.Name.LocalName;
                if (string.Equals(local, "Property", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(local, "Prop", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(local, "Attribute", StringComparison.OrdinalIgnoreCase))
                {
                    string name = child.Attribute("Name")?.Value ?? child.Attribute("name")?.Value
                               ?? child.Attribute("Key")?.Value ?? child.Attribute("key")?.Value;
                    string value = child.Attribute("Value")?.Value ?? child.Attribute("value")?.Value
                                ?? child.Value;
                    if (!string.IsNullOrEmpty(name))
                        ctrl.Properties.Add(new FdclProperty(name, value ?? string.Empty, MapDclAttrCategory(name)));
                    continue;
                }

                if (string.Equals(local, "Controls", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(local, "Children", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(local, "Items", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(local, "Pages", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (XElement nested in child.Elements())
                    {
                        if (LooksLikeControl(nested)) ctrl.Children.Add(ConvertXmlElement(nested));
                    }
                    continue;
                }

                if (LooksLikeControl(child)) ctrl.Children.Add(ConvertXmlElement(child));
            }
            return ctrl;
        }

        private static bool IsMetaAttribute(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "type":
                case "class":
                case "controltype":
                case "key":
                case "name":
                    return true;
                default:
                    return false;
            }
        }

        private static bool LooksLikeControl(XElement el)
        {
            if (el.Attribute("Type") != null || el.Attribute("type") != null ||
                el.Attribute("Class") != null || el.Attribute("ControlType") != null)
                return true;
            switch (el.Name.LocalName.ToLowerInvariant())
            {
                case "dialog": case "form": case "control": case "button": case "textbox":
                case "edit_box": case "checkbox": case "check_box": case "combobox":
                case "combo_box": case "listbox": case "list_box": case "radio":
                case "radio_button": case "label": case "text": case "image": case "tab":
                case "tab_control": case "tab_page": case "groupbox": case "group_box":
                case "slider": case "progressbar": case "progress_bar": case "tree": case "grid":
                    return true;
                default:
                    return false;
            }
        }

        // --- 编码检测 ---

        private static Encoding DetectEncoding(string path)
        {
            try
            {
                byte[] head = new byte[3];
                using (FileStream stream = File.OpenRead(path))
                {
                    int read = stream.Read(head, 0, 3);
                    if (read == 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF)
                        return new UTF8Encoding(true);
                }
                byte[] bytes = File.ReadAllBytes(path);
                try
                {
                    new UTF8Encoding(false, true).GetString(bytes);
                    return new UTF8Encoding(false);
                }
                catch
                {
                    return Encoding.GetEncoding("GB18030");
                }
            }
            catch
            {
                return new UTF8Encoding(false);
            }
        }
    }
}
