using System;
using System.Collections.Generic;

namespace FreePressIde.Dlx
{
    /// <summary>
    /// 生成"起步对话框"：一个组 + 一个字符串输入 + 一个开关。
    /// 模板工程和「新建文件 → .dlx」都走这里，保证产出的 XML 结构与 NX 自己保存的一致
    /// （块都是从真实模板克隆的，只有 ID / 标题是我们填的）。
    /// </summary>
    public static class DlxStarter
    {
        public static string Create(string title, string fileName)
        {
            try
            {
                DlxDocument doc = DlxDocument.CreateNew(string.IsNullOrEmpty(title) ? "Dialog" : title);
                doc.FilePath = string.IsNullOrEmpty(fileName) ? "Dialog.dlx" : fileName;

                DlxBlockTemplate groupTemplate = DlxTemplateCatalog.Find("UGS::UICOMP_group");
                DlxBlock group = null;
                if (groupTemplate != null)
                {
                    group = DlxTemplateCatalog.Instantiate(doc, groupTemplate, null);
                    if (group != null)
                    {
                        group.Id = "group1";
                        group.ApiName = "group1";
                        SetLabel(group, "参数");
                        doc.AppendTopLevel(group, -1);
                    }
                }

                DlxBlock text = Add(doc, group, "UICOMP_string", "text1", "名称");
                DlxBlock toggle = Add(doc, group, "UICOMP_toggle", "toggle1", "启用");

                if (text != null)
                {
                    DlxProperty value = text.Property("Value");
                    if (value != null && string.IsNullOrEmpty(value.RawValue))
                    {
                        value.RawValue = string.Empty;
                    }
                }
                if (toggle != null)
                {
                    DlxProperty value = toggle.Property("Value");
                    if (value != null && value.IsLogical)
                    {
                        value.BoolValue = true;
                    }
                }

                return doc.ToXml();
            }
            catch (Exception)
            {
                // 模板资源缺失时退回一个最小但结构正确的空对话框，不让新建流程中断
                return DlxDocument.CreateNew(string.IsNullOrEmpty(title) ? "Dialog" : title).ToXml();
            }
        }

        private static DlxBlock Add(DlxDocument doc, DlxBlock parent, string className, string id, string label)
        {
            DlxBlockTemplate template = DlxTemplateCatalog.Find(className);
            if (template == null)
            {
                return null;
            }
            DlxBlock block = DlxTemplateCatalog.Instantiate(doc, template, parent);
            if (block == null)
            {
                return null;
            }
            block.Id = id;
            block.ApiName = id;
            SetLabel(block, label);
            if (parent != null)
            {
                parent.AppendChild(block, -1);
            }
            else
            {
                doc.AppendTopLevel(block, -1);
            }
            return block;
        }

        private static void SetLabel(DlxBlock block, string label)
        {
            DlxProperty p = block.Property("Label") ?? block.Property("Title");
            if (p != null)
            {
                p.RawValue = label;
            }
        }
    }
}
