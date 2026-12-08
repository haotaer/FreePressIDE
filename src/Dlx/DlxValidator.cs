using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace FreePressIde.Dlx
{
    public enum DlxIssueLevel
    {
        Error,
        Warning,
        Info
    }

    public sealed class DlxIssue
    {
        public DlxIssueLevel Level;
        public string Code;
        public string Message;
        /// <summary>出错块的 API 名（可空），点选问题时用来定位。</summary>
        public string BlockId;

        public override string ToString()
        {
            string tag = Level == DlxIssueLevel.Error ? "错误" : Level == DlxIssueLevel.Warning ? "警告" : "提示";
            return "[" + tag + "] " + (string.IsNullOrEmpty(BlockId) ? "" : BlockId + "：") + Message;
        }
    }

    /// <summary>
    /// 保存前体检：NX 打开 .dlx 时不校验这些东西，错了只会在运行时看到
    /// "GetBlock 返回 null" 或者一片空白，所以在设计器里先拦。
    /// </summary>
    public static class DlxValidator
    {
        private static readonly Regex Identifier = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

        public static List<DlxIssue> Validate(DlxDocument doc)
        {
            List<DlxIssue> issues = new List<DlxIssue>();
            if (doc == null)
            {
                issues.Add(new DlxIssue { Level = DlxIssueLevel.Error, Code = "DLX000", Message = "没有文档。" });
                return issues;
            }

            if (string.IsNullOrWhiteSpace((string)doc.Root.Attribute("NX")))
            {
                issues.Add(new DlxIssue { Level = DlxIssueLevel.Warning, Code = "DLX001", Message = "Dialog/@NX 为空，NX 会按最老版本兼容模式打开。" });
            }
            if (string.IsNullOrWhiteSpace(doc.Title))
            {
                issues.Add(new DlxIssue { Level = DlxIssueLevel.Warning, Code = "DLX002", Message = "对话框标题为空，NX 里会显示空白标题。" });
            }
            if (doc.Blocks.Count == 0)
            {
                issues.Add(new DlxIssue { Level = DlxIssueLevel.Warning, Code = "DLX003", Message = "对话框里没有任何块。" });
            }

            HashSet<string> apiNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DlxBlock block in doc.AllBlocks)
            {
                string id = block.Id;
                if (string.IsNullOrWhiteSpace(id))
                {
                    issues.Add(new DlxIssue { Level = DlxIssueLevel.Error, Code = "DLX010", Message = "块没有 id。", BlockId = block.Presentation });
                }
                else if (!ids.Add(id))
                {
                    issues.Add(new DlxIssue { Level = DlxIssueLevel.Error, Code = "DLX011", Message = "块 id 重复：" + id, BlockId = id });
                }
                if (!string.IsNullOrEmpty(id) && !Identifier.IsMatch(id))
                {
                    issues.Add(new DlxIssue { Level = DlxIssueLevel.Error, Code = "DLX012", Message = "块 id 不是合法标识符（只能字母/数字/下划线，不能数字开头）：" + id, BlockId = id });
                }

                string api = block.ApiName;
                if (string.IsNullOrWhiteSpace(api))
                {
                    issues.Add(new DlxIssue { Level = DlxIssueLevel.Error, Code = "DLX020", Message = "API Name 为空，GetBlock 拿不到这个控件。", BlockId = id });
                }
                else
                {
                    if (!Identifier.IsMatch(api))
                    {
                        issues.Add(new DlxIssue { Level = DlxIssueLevel.Error, Code = "DLX021", Message = "API Name 不是合法标识符：" + api, BlockId = id });
                    }
                    if (!apiNames.Add(api))
                    {
                        issues.Add(new DlxIssue { Level = DlxIssueLevel.Error, Code = "DLX022", Message = "API Name 重复：" + api + "（NX 会只认第一个）", BlockId = id });
                    }
                }

                if (block.IsVisible && string.IsNullOrWhiteSpace(block.DisplayLabel) && NeedsLabel(block.ClassName))
                {
                    issues.Add(new DlxIssue { Level = DlxIssueLevel.Warning, Code = "DLX030", Message = "可见控件没有标题文字。", BlockId = id });
                }
                if (block.IsContainer && block.Children.Count == 0)
                {
                    issues.Add(new DlxIssue { Level = DlxIssueLevel.Info, Code = "DLX031", Message = "容器里没有子控件。", BlockId = id });
                }

                foreach (DlxProperty p in block.Properties)
                {
                    if (p.IsEnum && p.Options.Count > 1 && !string.IsNullOrEmpty(p.Selected))
                    {
                        bool found = p.Options.Any(o => o.Value == p.Selected);
                        if (!found)
                        {
                            issues.Add(new DlxIssue
                            {
                                Level = DlxIssueLevel.Error,
                                Code = "DLX040",
                                Message = "属性 " + p.Name + " 的选中值 " + p.Selected + " 不在选项里。",
                                BlockId = id
                            });
                        }
                    }
                    if (string.Equals(p.Id, "Icon", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(p.Id, "Bitmap", StringComparison.OrdinalIgnoreCase))
                    {
                        string file = p.RawValue;
                        if (!string.IsNullOrEmpty(file) && (file.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase) ||
                                                            file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
                        {
                            if (Path.IsPathRooted(file) ? !File.Exists(file) : false)
                            {
                                issues.Add(new DlxIssue { Level = DlxIssueLevel.Warning, Code = "DLX050", Message = "位图文件不存在：" + file, BlockId = id });
                            }
                        }
                    }
                }

                int depth = 0;
                for (DlxBlock p = block.Parent; p != null; p = p.Parent)
                {
                    depth++;
                }
                if (depth > 8)
                {
                    issues.Add(new DlxIssue { Level = DlxIssueLevel.Warning, Code = "DLX060", Message = "嵌套超过 8 层，NX 对话框会难以阅读。", BlockId = id });
                }
            }

            // 槽里的 id 与 item 的 id 不一致 → NX 会丢控件
            foreach (DlxBlock parent in doc.AllBlocks.Where(b => b.IsContainer))
            {
                System.Xml.Linq.XElement container = parent.ContainerItems;
                if (container == null)
                {
                    continue;
                }
                foreach (System.Xml.Linq.XElement prop in container.Elements().Where(e => e.Name.LocalName == "Property"))
                {
                    System.Xml.Linq.XElement item = prop.Elements().FirstOrDefault(e => e.Name.LocalName == "item");
                    if (item == null)
                    {
                        issues.Add(new DlxIssue { Level = DlxIssueLevel.Error, Code = "DLX070", Message = "容器槽 [" + (string)prop.Attribute("id") + "] 里没有块内容。", BlockId = parent.Id });
                        continue;
                    }
                    string slotId = (string)prop.Attribute("id");
                    string itemId = (string)item.Attribute("id");
                    if (!string.Equals(slotId, itemId, StringComparison.Ordinal))
                    {
                        issues.Add(new DlxIssue { Level = DlxIssueLevel.Error, Code = "DLX071", Message = "容器槽 id (" + slotId + ") 与块 id (" + itemId + ") 不一致。", BlockId = parent.Id });
                    }
                }
            }

            return issues;
        }

        private static bool NeedsLabel(string className)
        {
            if (string.IsNullOrEmpty(className))
            {
                return false;
            }
            // 分隔线、绘图区、滚动窗口这类本来就不带标题
            return className.IndexOf("separator", StringComparison.OrdinalIgnoreCase) < 0
                && className.IndexOf("DrawingArea", StringComparison.OrdinalIgnoreCase) < 0
                && className.IndexOf("ScrolledWindow", StringComparison.OrdinalIgnoreCase) < 0
                && className.IndexOf("TableLayout", StringComparison.OrdinalIgnoreCase) < 0;
        }
    }
}
