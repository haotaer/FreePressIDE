using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace FreePressIde.Dlx
{
    /// <summary>一个 enum 属性的可选值（对应 &lt;Option name=".." value=".."/&gt;）。</summary>
    public sealed class DlxOption
    {
        public string Name;
        public string Value;

        public override string ToString()
        {
            return Name;
        }
    }

    /// <summary>
    /// Block Styler 对话框里的一个属性。.dlx 的每个控件都靠一张属性表描述，
    /// 属性节点本身长这样：
    ///   &lt;Property id="Label" name="Label" type="utfstring" group="Block Specific::" value="String"/&gt;
    /// 枚举多一个 selected（存的是 Option 的 value），逻辑值是 True/False 字符串。
    /// </summary>
    public sealed class DlxProperty
    {
        public readonly XElement Element;

        public DlxProperty(XElement element)
        {
            Element = element;
        }

        public string Id { get { return (string)Element.Attribute("id") ?? string.Empty; } }
        public string Name { get { return (string)Element.Attribute("name") ?? Id; } }
        public string Type { get { return (string)Element.Attribute("type") ?? "string"; } }
        public string Group { get { return (string)Element.Attribute("group") ?? string.Empty; } }
        public string Sname { get { return (string)Element.Attribute("sname") ?? string.Empty; } }

        public string RawValue
        {
            get { return (string)Element.Attribute("value") ?? string.Empty; }
            set
            {
                if (value == null)
                {
                    Element.Attribute("value")?.Remove();
                }
                else
                {
                    Element.SetAttributeValue("value", value);
                }
            }
        }

        public string Selected
        {
            get { return (string)Element.Attribute("selected") ?? string.Empty; }
            set
            {
                if (string.IsNullOrEmpty(value))
                {
                    Element.Attribute("selected")?.Remove();
                }
                else
                {
                    Element.SetAttributeValue("selected", value);
                }
            }
        }

        public bool IsEnum { get { return string.Equals(Type, "enum", StringComparison.OrdinalIgnoreCase); } }
        public bool IsLogical { get { return string.Equals(Type, "logical", StringComparison.OrdinalIgnoreCase); } }
        public bool IsInteger { get { return string.Equals(Type, "integer", StringComparison.OrdinalIgnoreCase); } }
        public bool IsDouble { get { return string.Equals(Type, "double", StringComparison.OrdinalIgnoreCase); } }
        public bool IsText
        {
            get
            {
                string t = Type.ToLowerInvariant();
                return t == "string" || t == "utfstring";
            }
        }
        /// <summary>容器属性（Members）不可在属性表里直接改，靠树/画布拖放维护。</summary>
        public bool IsContainerSlot
        {
            get { return string.Equals(Id, "Members", StringComparison.OrdinalIgnoreCase); }
        }

        public List<DlxOption> Options
        {
            get
            {
                List<DlxOption> list = new List<DlxOption>();
                foreach (XElement o in Element.Elements().Where(e => e.Name.LocalName == "Option"))
                {
                    list.Add(new DlxOption
                    {
                        Name = (string)o.Attribute("name") ?? string.Empty,
                        Value = (string)o.Attribute("value") ?? string.Empty
                    });
                }
                return list;
            }
        }

        public bool BoolValue
        {
            get { return string.Equals(RawValue, "True", StringComparison.OrdinalIgnoreCase) || RawValue == "1"; }
            set { RawValue = value ? "True" : "False"; }
        }

        public int IntValue
        {
            get
            {
                int v;
                return int.TryParse(RawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
            }
            set { RawValue = value.ToString(CultureInfo.InvariantCulture); }
        }

        public double DoubleValue
        {
            get
            {
                double v;
                return double.TryParse(RawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
            }
            set { RawValue = value.ToString("0.######", CultureInfo.InvariantCulture); }
        }

        /// <summary>枚举当前选中的 option（找不到就返回第一个，避免空下拉）。</summary>
        public DlxOption SelectedOption
        {
            get
            {
                List<DlxOption> options = Options;
                if (options.Count == 0)
                {
                    return null;
                }
                string sel = Selected;
                if (!string.IsNullOrEmpty(sel))
                {
                    DlxOption hit = options.FirstOrDefault(o => o.Value == sel);
                    if (hit != null)
                    {
                        return hit;
                    }
                }
                // 有的文件只写 value 不写 selected
                string val = RawValue;
                if (!string.IsNullOrEmpty(val))
                {
                    DlxOption byValue = options.FirstOrDefault(o => o.Value == val);
                    if (byValue != null)
                    {
                        return byValue;
                    }
                }
                return options[0];
            }
        }

        public void SelectOption(DlxOption option)
        {
            if (option == null)
            {
                return;
            }
            Selected = option.Value;
            // 保持 value 与 selected 一致：NX 两处都会读
            if (!string.IsNullOrEmpty(RawValue) || Element.Attribute("value") != null)
            {
                RawValue = option.Value;
            }
        }

        public override string ToString()
        {
            return Name + " = " + (IsEnum && SelectedOption != null ? SelectedOption.Name : RawValue);
        }
    }

    /// <summary>一个块（item 节点）。子块在 Members → ContainerItems → Property(type=uicomp) → item 里。</summary>
    public sealed class DlxBlock
    {
        public readonly XElement Item;
        public readonly DlxDocument Document;

        public DlxBlock(XElement item, DlxDocument document)
        {
            Item = item;
            Document = document;
        }

        public string Id
        {
            get { return (string)Item.Attribute("id") ?? string.Empty; }
            set
            {
                Item.SetAttributeValue("id", value);
                Item.SetAttributeValue("name", value);
            }
        }

        public string Presentation { get { return (string)Item.Attribute("presentation") ?? string.Empty; } }
        public string ClassName { get { return (string)Item.Attribute("class") ?? string.Empty; } }

        public List<DlxProperty> Properties
        {
            get
            {
                XElement list = Item.Element(Item.Name.Namespace + "PropertyList");
                if (list == null)
                {
                    list = Item.Elements().FirstOrDefault(e => e.Name.LocalName == "PropertyList");
                }
                if (list == null)
                {
                    return new List<DlxProperty>();
                }
                return list.Elements().Where(e => e.Name.LocalName == "Property").Select(e => new DlxProperty(e)).ToList();
            }
        }

        public DlxProperty Property(string id)
        {
            return Properties.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Block Styler 的"块 ID"，代码生成时就是 GetBlock 用的名字。</summary>
        public string ApiName
        {
            get
            {
                DlxProperty p = Property("API Name");
                string v = p != null ? p.RawValue : null;
                return string.IsNullOrWhiteSpace(v) ? Id : v;
            }
            set
            {
                DlxProperty p = Property("API Name");
                if (p != null)
                {
                    p.RawValue = value;
                }
            }
        }

        /// <summary>用户在 NX 里看到的那行字（组用 Title，其它用 Label）。</summary>
        public string DisplayLabel
        {
            get
            {
                DlxProperty label = Property("Label") ?? Property("Title");
                return label != null ? label.RawValue : string.Empty;
            }
        }

        public bool IsVisible
        {
            get
            {
                DlxProperty p = Property("Visibility");
                return p == null || p.BoolValue;
            }
        }

        public bool IsEnabled
        {
            get
            {
                DlxProperty p = Property("Sensitivity");
                return p == null || p.BoolValue;
            }
        }

        /// <summary>可以装子块（组、Tab 页、滚动窗口等）。判据是属性表里有没有 Members 槽。</summary>
        public bool IsContainer
        {
            get { return ContainerItems != null; }
        }

        private XElement MembersSlot
        {
            get
            {
                XElement list = Item.Elements().FirstOrDefault(e => e.Name.LocalName == "PropertyList");
                if (list == null)
                {
                    return null;
                }
                return list.Elements().FirstOrDefault(e =>
                    e.Name.LocalName == "Property" &&
                    string.Equals((string)e.Attribute("id"), "Members", StringComparison.OrdinalIgnoreCase));
            }
        }

        /// <summary>Members → PropertyList(id=ContainerItems)：子块槽的容器。</summary>
        public XElement ContainerItems
        {
            get
            {
                XElement slot = MembersSlot;
                if (slot == null)
                {
                    return null;
                }
                return slot.Elements().FirstOrDefault(e => e.Name.LocalName == "PropertyList");
            }
        }

        public List<DlxBlock> Children
        {
            get
            {
                List<DlxBlock> list = new List<DlxBlock>();
                XElement container = ContainerItems;
                if (container == null)
                {
                    return list;
                }
                foreach (XElement prop in container.Elements().Where(e => e.Name.LocalName == "Property"))
                {
                    XElement item = prop.Elements().FirstOrDefault(e => e.Name.LocalName == "item");
                    if (item != null)
                    {
                        list.Add(new DlxBlock(item, Document));
                    }
                }
                return list;
            }
        }

        public DlxBlock Parent
        {
            get
            {
                XElement prop = Item.Parent;
                if (prop == null || prop.Name.LocalName != "Property")
                {
                    return null;
                }
                XElement container = prop.Parent;         // PropertyList(id=ContainerItems)
                if (container == null)
                {
                    return null;
                }
                // 中间还隔着：容器槽 Property(id=Members) → 外层 PropertyList → 才是父 item
                for (XElement e = container.Parent; e != null; e = e.Parent)
                {
                    if (e.Name.LocalName == "item")
                    {
                        return new DlxBlock(e, Document);
                    }
                    if (e.Name.LocalName == "Dialog")
                    {
                        break;
                    }
                }
                return null;
            }
        }

        /// <summary>在容器末尾追加一个子块（含 Property 槽 + item 本体）。</summary>
        public void AppendChild(DlxBlock child, int index = -1)
        {
            XElement container = ContainerItems;
            if (container == null)
            {
                throw new InvalidOperationException("这个块不能装子控件：" + Presentation);
            }
            XElement item = child.Item;
            XElement slot = new XElement(item.Name.Namespace + "Property",
                new XAttribute("id", child.Id),
                new XAttribute("mask", "256"),
                new XAttribute("name", child.Id),
                new XAttribute("type", "uicomp"),
                new XAttribute("class", child.ClassName),
                new XAttribute("hierarchy", ClassName),
                new XAttribute("presentation", child.Presentation));
            slot.Add(item);

            List<XElement> slots = container.Elements().Where(e => e.Name.LocalName == "Property").ToList();
            if (index < 0 || index >= slots.Count)
            {
                container.Add(slot);
            }
            else
            {
                slots[index].AddBeforeSelf(slot);
            }
        }

        /// <summary>把子块从父容器摘下来（节点保留，可用于移动）。</summary>
        public void Detach()
        {
            XElement slot = Item.Parent;
            if (slot == null)
            {
                return;
            }
            if (slot.Name.LocalName == "Property")
            {
                slot.Remove();
            }
            else
            {
                Item.Remove();
            }
        }

        public int IndexInParent()
        {
            DlxBlock parent = Parent;
            if (parent == null)
            {
                return Document.Blocks.IndexOf(this);
            }
            List<DlxBlock> siblings = parent.Children;
            for (int i = 0; i < siblings.Count; i++)
            {
                if (ReferenceEquals(siblings[i].Item, Item))
                {
                    return i;
                }
            }
            return -1;
        }

        public override string ToString()
        {
            string label = DisplayLabel;
            return string.IsNullOrEmpty(label) ? ApiName : label + "  (" + ApiName + ")";
        }
    }

    /// <summary>
    /// 一个 .dlx（NX Block Styler 对话框）。结构：
    ///   Dialog
    ///     item*                       顶层块
    ///     PropertyList(id=id)         对话框属性（标题、导航按钮、尺寸策略）
    ///     AutoGenData                 代码生成开关（回调、语言）
    /// 保存时保持 NX 的单行写法，避免和 NX 自己保存的结果产生无意义差异。
    /// </summary>
    public sealed class DlxDocument
    {
        private XDocument _xml;
        public string FilePath { get; set; }
        /// <summary>载入时的原始文本（判断"有没有改过"）。</summary>
        public string OriginalText { get; private set; }

        public XElement Root { get { return _xml.Root; } }

        private DlxDocument()
        {
        }

        public static DlxDocument CreateNew(string title, string nxVersion = "2406")
        {
            string xml =
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n\r\n" +
                "<Dialog NX=\"" + Security(nxVersion) + "\" id=\"Dialog\" name=\"Dialog\" type=\"uicomp\" " +
                "class=\"\" notes=\"\" title=\"\" creator=\"\" version=\"1.0.0\" Expanded=\"1\" ContainerItems=\"1\">" +
                "<PropertyList id=\"id\" mode=\"0\">" +
                "<Property id=\"Title\" mask=\"0\" name=\"Title\" type=\"utfstring\" group=\"General::\" sname=\"Label\" value=\"" + Security(title ?? "Dialog") + "\" source=\"1\"/> " +
                "<Property id=\"Sensitivity\" mask=\"0\" name=\"Sensitivity\" type=\"logical\" group=\"General::\" sname=\"Enable\" value=\"True\" source=\"1\"/>" +
                "<Property id=\"DockPolicy\" mask=\"0\" name=\"DockPolicy\" type=\"enum\" group=\"General::Other::\" sname=\"Dialog Sizing\" source=\"1\" selected=\"1\">" +
                "<Option name=\"Allow Resize\" value=\"0\"/><Option name=\"Follow Policy\" value=\"1\"/>" +
                "</Property>" +
                "<Property id=\"NavigationStyle\" mask=\"393216\" name=\"NavigationStyle\" type=\"enum\" group=\"General::Other::\" sname=\"Navigation Style\" source=\"1\" selected=\"0\">" +
                "<Option name=\"OK Cancel\" value=\"0\"/><Option name=\"Close\" value=\"1\"/><Option name=\"OK Apply Cancel\" value=\"2\"/>" +
                "</Property>" +
                "</PropertyList>" +
                "<AutoGenData><PropertyList id=\"id\" mode=\"0\">" +
                "<Property id=\"Generate Comment\" mask=\"0\" name=\"Generate Comment\" type=\"logical\" group=\"General::\" sname=\"Generate Comment\" value=\"True\" source=\"3\"/>" +
                "<Property id=\"Generate Partial Classes\" mask=\"0\" name=\"Generate Partial Classes\" type=\"logical\" group=\"General::\" sname=\"Generate Partial Classes\" value=\"True\" source=\"3\"/>" +
                "<Property id=\"Update\" mask=\"0\" name=\"Update\" type=\"logical\" group=\"Dialog Callbacks::\" sname=\"Update\" value=\"True\" source=\"3\"/>" +
                "<Property id=\"OK\" mask=\"0\" name=\"OK\" type=\"logical\" group=\"Dialog Callbacks::\" sname=\"OK\" value=\"True\" source=\"3\"/>" +
                "<Property id=\"Apply\" mask=\"2\" name=\"Apply\" type=\"logical\" group=\"Dialog Callbacks::\" sname=\"Apply\" value=\"False\" source=\"3\"/>" +
                "<Property id=\"Cancel\" mask=\"0\" name=\"Cancel\" type=\"logical\" group=\"Dialog Callbacks::\" sname=\"Cancel\" value=\"False\" source=\"3\"/>" +
                "<Property id=\"Close\" mask=\"4\" name=\"Close\" type=\"logical\" group=\"Dialog Callbacks::\" sname=\"Close\" value=\"False\" source=\"3\"/>" +
                "<Property id=\"Initialize\" mask=\"2\" name=\"Initialize\" type=\"logical\" group=\"Dialog Callbacks::\" sname=\"Initialize\" value=\"True\" source=\"3\"/>" +
                "<Property id=\"Dialog Shown\" mask=\"0\" name=\"Dialog Shown\" type=\"logical\" group=\"Dialog Callbacks::\" sname=\"Dialog Shown\" value=\"True\" source=\"3\"/>" +
                "<Property id=\"Automation Language\" mask=\"384\" name=\"Automation Language\" type=\"enum\" group=\"General::\" sname=\"Language\" source=\"3\" selected=\"3\">" +
                "<Option name=\"VB.NET\" value=\"0\"/><Option name=\"C++\" value=\"1\"/><Option name=\"Java\" value=\"2\"/><Option name=\"C#\" value=\"3\"/><Option name=\"VB.NET for SNAP\" value=\"5\"/>" +
                "</Property>" +
                "</PropertyList></AutoGenData>" +
                "</Dialog>";

            XDocument doc = XDocument.Parse(xml, LoadOptions.PreserveWhitespace);
            DlxDocument result = new DlxDocument { _xml = doc, OriginalText = xml };
            return result;
        }

        public static DlxDocument Load(string path)
        {
            string text = File.ReadAllText(path, Encoding.UTF8);
            XDocument doc = XDocument.Parse(text, LoadOptions.PreserveWhitespace);
            if (doc.Root == null || doc.Root.Name.LocalName != "Dialog")
            {
                // NX 里还有一类 .dlx 是"单个块的模板片段"（根节点 <item>，例如 SNAP 的 string.dlx）。
                // 它不是对话框，设计器打不开，但可以当块模板用。
                if (doc.Root != null && (doc.Root.Name.LocalName == "item" || doc.Root.Name.LocalName == "Property"))
                {
                    throw new InvalidDataException(
                        "这是块模板片段（根节点 <item>），不是完整对话框：" + Path.GetFileName(path));
                }
                throw new InvalidDataException("不是 NX Block Styler 对话框（根节点应为 <Dialog>）：" + Path.GetFileName(path));
            }
            return new DlxDocument { _xml = doc, FilePath = path, OriginalText = text };
        }

        public static DlxDocument Parse(string text)
        {
            XDocument doc = XDocument.Parse(text, LoadOptions.PreserveWhitespace);
            if (doc.Root == null || doc.Root.Name.LocalName != "Dialog")
            {
                throw new InvalidDataException("根节点不是 <Dialog>。");
            }
            return new DlxDocument { _xml = doc, OriginalText = text };
        }

        /// <summary>顶层块（Dialog 直接子节点里的 item）。</summary>
        public List<DlxBlock> Blocks
        {
            get
            {
                return Root.Elements().Where(e => e.Name.LocalName == "item")
                    .Select(e => new DlxBlock(e, this)).ToList();
            }
        }

        public IEnumerable<DlxBlock> AllBlocks
        {
            get
            {
                foreach (DlxBlock b in Blocks)
                {
                    foreach (DlxBlock d in Descend(b))
                    {
                        yield return d;
                    }
                }
            }
        }

        private static IEnumerable<DlxBlock> Descend(DlxBlock block)
        {
            yield return block;
            foreach (DlxBlock child in block.Children)
            {
                foreach (DlxBlock d in Descend(child))
                {
                    yield return d;
                }
            }
        }

        public DlxBlock Find(string apiNameOrId)
        {
            if (string.IsNullOrEmpty(apiNameOrId))
            {
                return null;
            }
            return AllBlocks.FirstOrDefault(b =>
                string.Equals(b.Id, apiNameOrId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(b.ApiName, apiNameOrId, StringComparison.OrdinalIgnoreCase));
        }

        private XElement DialogPropertyList
        {
            get
            {
                return Root.Elements().FirstOrDefault(e =>
                    e.Name.LocalName == "PropertyList" &&
                    string.Equals((string)e.Attribute("id"), "id", StringComparison.OrdinalIgnoreCase));
            }
        }

        public List<DlxProperty> DialogProperties
        {
            get
            {
                XElement list = DialogPropertyList;
                return list == null
                    ? new List<DlxProperty>()
                    : list.Elements().Where(e => e.Name.LocalName == "Property").Select(e => new DlxProperty(e)).ToList();
            }
        }

        public DlxProperty DialogProperty(string id)
        {
            return DialogProperties.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        public string Title
        {
            get
            {
                DlxProperty p = DialogProperty("Title");
                return p != null ? p.RawValue : string.Empty;
            }
            set
            {
                DlxProperty p = DialogProperty("Title");
                if (p != null)
                {
                    p.RawValue = value;
                }
            }
        }

        public List<DlxProperty> AutoGenProperties
        {
            get
            {
                XElement gen = Root.Elements().FirstOrDefault(e => e.Name.LocalName == "AutoGenData");
                XElement list = gen != null
                    ? gen.Elements().FirstOrDefault(e => e.Name.LocalName == "PropertyList")
                    : null;
                return list == null
                    ? new List<DlxProperty>()
                    : list.Elements().Where(e => e.Name.LocalName == "Property").Select(e => new DlxProperty(e)).ToList();
            }
        }

        public DlxProperty AutoGenProperty(string id)
        {
            return AutoGenProperties.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>把块加到顶层（插在对话框属性表之前，保持 NX 的节点顺序）。</summary>
        public void AppendTopLevel(DlxBlock block, int index = -1)
        {
            List<XElement> items = Root.Elements().Where(e => e.Name.LocalName == "item").ToList();
            if (index < 0 || index >= items.Count)
            {
                XElement before = Root.Elements().FirstOrDefault(e => e.Name.LocalName == "PropertyList");
                if (before != null)
                {
                    before.AddBeforeSelf(block.Item);
                }
                else
                {
                    Root.Add(block.Item);
                }
            }
            else
            {
                items[index].AddBeforeSelf(block.Item);
            }
        }

        public void Remove(DlxBlock block)
        {
            block.Detach();
        }

        /// <summary>生成一个不冲突的块 ID：前缀 + 数字。</summary>
        public string NewId(string prefix)
        {
            string p = string.IsNullOrEmpty(prefix) ? "block" : prefix;
            for (int i = 0; ; i++)
            {
                string candidate = p + i.ToString(CultureInfo.InvariantCulture);
                if (Find(candidate) == null)
                {
                    return candidate;
                }
            }
        }

        public string ToXml()
        {
            XmlWriterSettings settings = new XmlWriterSettings
            {
                Indent = false,
                OmitXmlDeclaration = false,
                Encoding = new UTF8Encoding(false),
                NewLineChars = "\r\n"
            };
            StringBuilder sb = new StringBuilder();
            using (XmlWriter writer = XmlWriter.Create(sb, settings))
            {
                _xml.Save(writer);
            }
            string body = sb.ToString();
            // NX 自己的文件在声明后留一个空行；保持一致，读回去时也少一层差异
            int declEnd = body.IndexOf("?>", StringComparison.Ordinal);
            if (declEnd > 0)
            {
                int insert = declEnd + 2;
                string rest = body.Substring(insert);
                if (!rest.StartsWith("\r\n\r\n", StringComparison.Ordinal))
                {
                    body = body.Substring(0, insert) + "\r\n\r\n" + rest.TrimStart('\r', '\n');
                }
            }
            return body;
        }

        public void Save(string path = null)
        {
            string target = path ?? FilePath;
            if (string.IsNullOrEmpty(target))
            {
                throw new InvalidOperationException("没有保存路径。");
            }
            File.WriteAllText(target, ToXml(), new UTF8Encoding(false));
            FilePath = target;
            OriginalText = ToXml();
        }

        public bool IsDirty
        {
            get { return ToXml() != (OriginalText ?? string.Empty); }
        }

        private static string Security(string value)
        {
            return (value ?? string.Empty)
                .Replace("&", "&amp;").Replace("\"", "&quot;")
                .Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
