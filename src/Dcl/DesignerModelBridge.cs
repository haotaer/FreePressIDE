using System;
using System.Collections.Generic;
using System.Globalization;
using FreePressIde.Editing;

namespace FreePressIde.Dcl
{
    /// <summary>
    /// DCL 真实模型（DclDocument / DclTile）与设计器模型（DesignerControlInfo）之间的桥。
    ///
    /// 背景：仓库里原本有两套 DCL 解析 —— 一套是 src\Dcl 的正经解析器（保留属性顺序、能写回源码），
    /// 另一套在 DesignerTools 里用正则临时解析成 DesignerControlInfo，供"格式互转 / 校验 / 间距分析"用。
    /// 正则那套遇到 boxed_column 嵌套、注释、转义引号就会走形。这里统一成"用真实解析器解析，
    /// 再转成设计器模型"，让互转、校验、分布这些功能吃到的是同一棵树。
    /// </summary>
    public static class DesignerModelBridge
    {
        private static readonly string[] GeometryAttributes = { "width", "height", "x", "y", "fixed_width", "fixed_height" };

        /// <summary>用真实 DCL 解析器把源码转成设计器模型；解析失败返回 null（不抛）。</summary>
        public static DesignerControlInfo FromDclSource(string source)
        {
            if (string.IsNullOrWhiteSpace(source))
            {
                return null;
            }
            DclDocument document;
            string error;
            if (!DclParser.TryParse(source, out document, out error) || document == null)
            {
                return null;
            }
            return FromDocument(document);
        }

        /// <summary>取文档里第一个对话框转成设计器模型。</summary>
        public static DesignerControlInfo FromDocument(DclDocument document)
        {
            if (document == null || document.Dialogs.Count == 0)
            {
                return null;
            }
            return ToControlInfo(document.Dialogs[0], true);
        }

        public static DesignerControlInfo ToControlInfo(DclTile tile, bool isRoot)
        {
            if (tile == null)
            {
                return null;
            }
            var info = new DesignerControlInfo
            {
                Type = tile.Type,
                Name = isRoot ? (string.IsNullOrEmpty(tile.Name) ? "dialog" : tile.Name) : (tile.Key ?? string.Empty)
            };

            foreach (DclAttribute attribute in tile.Attributes)
            {
                if (attribute == null || string.IsNullOrEmpty(attribute.Name))
                {
                    continue;
                }
                info.Properties[attribute.Name] = attribute.Value ?? string.Empty;
            }

            info.Width = ReadNumber(info, "width");
            info.Height = ReadNumber(info, "height");
            info.X = ReadNumber(info, "x");
            info.Y = ReadNumber(info, "y");

            foreach (DclTile child in tile.Children)
            {
                DesignerControlInfo converted = ToControlInfo(child, false);
                if (converted != null)
                {
                    info.Children.Add(converted);
                }
            }
            return info;
        }

        /// <summary>设计器模型 → DCL 文档（属性全部按原顺序带回去）。</summary>
        public static DclDocument ToDocument(DesignerControlInfo root)
        {
            var document = new DclDocument();
            if (root == null)
            {
                return document;
            }
            DclTile dialog = ToTile(root, true);
            document.Dialogs.Add(dialog);
            return document;
        }

        public static DclTile ToTile(DesignerControlInfo info, bool isRoot)
        {
            if (info == null)
            {
                return null;
            }
            string type = string.IsNullOrEmpty(info.Type) ? (isRoot ? "dialog" : "row") : info.Type;
            var tile = new DclTile(type);
            if (isRoot)
            {
                tile.Name = string.IsNullOrEmpty(info.Name) ? "dialog" : info.Name;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> pair in info.Properties)
            {
                if (string.IsNullOrEmpty(pair.Key) || string.Equals(pair.Key, "key", StringComparison.OrdinalIgnoreCase) && isRoot)
                {
                    continue;
                }
                tile.Attributes.Add(new DclAttribute { Name = pair.Key, Value = pair.Value ?? string.Empty });
                seen.Add(pair.Key);
            }

            if (!isRoot && !string.IsNullOrEmpty(info.Name) && !seen.Contains("key"))
            {
                tile.Attributes.Add(new DclAttribute { Name = "key", Value = info.Name });
            }
            if (info.Width > 0 && !seen.Contains("width"))
            {
                tile.Attributes.Add(new DclAttribute { Name = "width", Value = FormatNumber(info.Width) });
            }
            if (info.Height > 0 && !seen.Contains("height"))
            {
                tile.Attributes.Add(new DclAttribute { Name = "height", Value = FormatNumber(info.Height) });
            }

            foreach (DesignerControlInfo child in info.Children)
            {
                DclTile childTile = ToTile(child, false);
                if (childTile != null)
                {
                    tile.Children.Add(childTile);
                }
            }
            return tile;
        }

        private static double ReadNumber(DesignerControlInfo info, string key)
        {
            string raw;
            if (!info.Properties.TryGetValue(key, out raw) || string.IsNullOrWhiteSpace(raw))
            {
                return 0;
            }
            double value;
            return double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : 0;
        }

        private static string FormatNumber(double value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
