using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace FreePressIde.Xaml
{
    /// <summary>
    /// XAML 结构检查（给 AI 工具和"改 XAML 前先体检"用）。
    ///
    /// 只做静态分析，不实例化控件：
    ///   * XML 是否格式良好（报错行号）；
    ///   * 控件类型统计；
    ///   * x:Name 清单（重名会报出来 —— 重名编译期才炸，很费时间）；
    ///   * 事件属性（Click= 之类）清单，便于对照后台有没有对应处理函数；
    ///   * DynamicResource / StaticResource 键清单。
    /// </summary>
    public static class XamlInspector
    {
        private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        /// <summary>匹配 {DynamicResource Key} / {StaticResource Key}（Key 里可能有扩展语法，取第一段）。</summary>
        private static readonly System.Text.RegularExpressions.Regex ResourceKeyRegex =
            new System.Text.RegularExpressions.Regex(
                @"\{(?:Dynamic|Static)Resource\s+([^\s\},]+)",
                System.Text.RegularExpressions.RegexOptions.Compiled);

        private static readonly HashSet<string> EventNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "Click", "MouseDoubleClick", "MouseDown", "MouseUp", "MouseMove",
            "MouseLeftButtonDown", "MouseLeftButtonUp", "PreviewMouseRightButtonDown",
            "SelectionChanged", "TextChanged", "KeyDown", "KeyUp", "PreviewKeyDown",
            "Checked", "Unchecked", "LostFocus", "GotFocus", "Loaded", "Closing", "Closed",
            "Drop", "DragOver", "SizeChanged", "ValueChanged", "ScrollChanged", "Executed",
            "CanExecute", "PreviewMouseDown", "PreviewMouseUp"
        };

        public static string Describe(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
            {
                return "XAML 为空";
            }
            XDocument document;
            try
            {
                document = XDocument.Parse(xaml, LoadOptions.SetLineInfo);
            }
            catch (Exception ex)
            {
                return "XML 解析失败：" + ex.Message;
            }

            var builder = new StringBuilder();
            XElement root = document.Root;
            builder.AppendLine("根元素: " + (root != null ? root.Name.LocalName : "（空）"));

            var elementCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var names = new List<KeyValuePair<string, int>>();
            var events = new List<string>();
            var resources = new SortedSet<string>(StringComparer.Ordinal);

            foreach (XElement element in document.Descendants())
            {
                string local = element.Name.LocalName;
                if (!elementCounts.ContainsKey(local))
                {
                    elementCounts[local] = 0;
                }
                elementCounts[local]++;

                XAttribute nameAttribute = element.Attribute(XamlNs + "Name");
                if (nameAttribute != null)
                {
                    names.Add(new KeyValuePair<string, int>(nameAttribute.Value, LineOf(element)));
                }

                foreach (XAttribute attribute in element.Attributes())
                {
                    string attributeName = attribute.Name.LocalName;
                    if (EventNames.Contains(attributeName))
                    {
                        events.Add(local + " " + attributeName + "=\"" + attribute.Value + "\" (第 "
                            + LineOf(element) + " 行)");
                    }
                    else if (attributeName == "Key")
                    {
                        resources.Add(attribute.Value);
                    }
                }

                // Text="{DynamicResource IdePanelBrush}" 这种要连资源键一起看
                foreach (XAttribute attribute in element.Attributes())
                {
                    string value = attribute.Value ?? string.Empty;
                    foreach (System.Text.RegularExpressions.Match match in ResourceKeyRegex.Matches(value))
                    {
                        string key = match.Groups[1].Value;
                        if (!string.IsNullOrEmpty(key))
                        {
                            resources.Add(key);
                        }
                    }
                }
            }

            builder.AppendLine("元素总数: " + document.Descendants().Count());
            builder.AppendLine();
            builder.AppendLine("控件类型（前 20）:");
            foreach (var pair in elementCounts.OrderByDescending(p => p.Value).Take(20))
            {
                builder.AppendLine("  " + pair.Key.PadRight(24) + pair.Value);
            }

            builder.AppendLine();
            var duplicates = names.GroupBy(n => n.Key, StringComparer.Ordinal)
                .Where(g => g.Count() > 1).ToList();
            builder.AppendLine("x:Name 共 " + names.Count + " 个"
                + (duplicates.Count > 0 ? "，重名 " + duplicates.Count + " 组（编译会报错！）" : "，无重名"));
            if (duplicates.Count > 0)
            {
                foreach (var group in duplicates)
                {
                    builder.AppendLine("  !! 重名 " + group.Key + " 出现在第 "
                        + string.Join(", ", group.Select(g => g.Value.ToString()).ToArray()) + " 行");
                }
            }

            builder.AppendLine();
            builder.AppendLine("事件绑定共 " + events.Count + " 处:");
            foreach (string line in events.Take(60))
            {
                builder.AppendLine("  " + line);
            }
            if (events.Count > 60)
            {
                builder.AppendLine("  ...（其余 " + (events.Count - 60) + " 处省略）");
            }

            builder.AppendLine();
            builder.AppendLine("资源键共 " + resources.Count + " 个: " + string.Join(", ", resources.ToArray()));
            return builder.ToString();
        }

        private static int LineOf(XElement element)
        {
            try
            {
                var info = (System.Xml.IXmlLineInfo)element;
                return info != null && info.HasLineInfo() ? info.LineNumber : 0;
            }
            catch
            {
                return 0;
            }
        }
    }
}
