using System;
using FreePress.LispDebugger.Core;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Indentation;

namespace FreePressIde.Editing
{
    /// <summary>
    /// AutoLISP 自动缩进：回车后按当前括号深度缩进 2 空格（与 LispFormatter 的格式化保持一致），
    /// 在字符串/块注释内部不缩进。没有它，写嵌套 progn/if 时要靠手数括号。
    /// </summary>
    public sealed class LispIndentationStrategy : IIndentationStrategy
    {
        public void IndentLine(TextDocument document, DocumentLine line)
        {
            if (document == null || line == null)
            {
                return;
            }
            try
            {
                int indent = LispFormatter.GetIndent(document.Text, line.Offset);
                if (indent < 0)
                {
                    return;   // 光标在字符串/块注释里，别动
                }
                string current = document.GetText(line);
                int existing = 0;
                while (existing < current.Length && (current[existing] == ' ' || current[existing] == '\t'))
                {
                    existing++;
                }
                if (existing == indent)
                {
                    return;
                }
                string prefix = new string(' ', indent);
                document.Replace(line.Offset, existing, prefix);
            }
            catch
            {
                // 缩进失败保持原样
            }
        }

        public void IndentLines(TextDocument document, int beginLine, int endLine)
        {
            if (document == null)
            {
                return;
            }
            for (int n = beginLine; n <= endLine && n <= document.LineCount; n++)
            {
                IndentLine(document, document.GetLineByNumber(n));
            }
        }
    }
}
