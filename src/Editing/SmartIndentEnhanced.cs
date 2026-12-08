using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: VS Code "Format Document" + "Format Selection"
    //  参考: src/vs/workbench/contrib/format/
    //
    //  智能缩进与自动格式化增强：
    //  1. 智能缩进计算（花括号对齐、嵌套层级）
    //  2. 文档格式化（对齐赋值号、整理空行）
    //  3. 选区格式化
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 智能缩进服务。增强 AvalonEdit 默认缩进策略。
    /// 对应 VS Code 的 smart indent + format on type。
    /// </summary>
    public sealed class SmartIndentEnhancedService
    {
        private static readonly Lazy<SmartIndentEnhancedService> _instance =
            new Lazy<SmartIndentEnhancedService>(() => new SmartIndentEnhancedService());
        public static SmartIndentEnhancedService Instance => _instance.Value;

        private SmartIndentEnhancedService() { }

        /// <summary>计算指定行应有的缩进。</summary>
        public string ComputeIndent(TextDocument document, int lineIndex)
        {
            if (lineIndex <= 0) return "";

            var currentIndent = "";
            for (int i = lineIndex - 1; i >= 0; i--)
            {
                var line = document.GetLineByNumber(i + 1);
                var text = document.GetText(line);
                if (string.IsNullOrWhiteSpace(text)) continue;

                currentIndent = ExtractIndent(text);

                // 上一行以 { 结尾 → 增加缩进
                var trimmed = text.TrimEnd();
                if (trimmed.EndsWith("{") || trimmed.EndsWith("(") || trimmed.EndsWith("["))
                    return currentIndent + GetIndentUnit(document);

                // 上一行以 } 结尾 → 减少缩进
                if (trimmed.EndsWith("}"))
                    return ReduceIndent(currentIndent, document);

                return currentIndent;
            }
            return "";
        }

        /// <summary>格式化整个文档。</summary>
        public string FormatDocument(string source, string indentUnit = "    ")
        {
            var lines = source.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            var result = new List<string>();
            var indentLevel = 0;

            foreach (var line in lines)
            {
                var trimmed = line.Trim();

                // 减少: 行首是 } 或 )
                if (trimmed.StartsWith("}") || trimmed.StartsWith(")"))
                {
                    indentLevel = Math.Max(0, indentLevel - 1);
                }

                // 设置缩进
                var newIndent = new string(' ', indentLevel * indentUnit.Length);
                result.Add(string.IsNullOrEmpty(trimmed) ? "" : newIndent + trimmed);

                // 统计花括号变化
                int openCount = trimmed.Count(c => c == '{');
                int closeCount = trimmed.Count(c => c == '}');
                int parenOpen = trimmed.Count(c => c == '(');
                int parenClose = trimmed.Count(c => c == ')');

                // 处理单行多重花括号
                int braceDelta = openCount - closeCount;
                if (braceDelta > 0) indentLevel += braceDelta;
                else if (braceDelta < 0) indentLevel = Math.Max(0, indentLevel + braceDelta);
            }

            // 移除连续空行（最多保留1个）
            var cleaned = new List<string>();
            int blankCount = 0;
            foreach (var line in result)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    blankCount++;
                    if (blankCount <= 1) cleaned.Add("");
                }
                else
                {
                    blankCount = 0;
                    cleaned.Add(line);
                }
            }

            // 移除文件头尾空行
            while (cleaned.Count > 0 && string.IsNullOrWhiteSpace(cleaned[0]))
                cleaned.RemoveAt(0);
            while (cleaned.Count > 0 && string.IsNullOrWhiteSpace(cleaned[cleaned.Count - 1]))
                cleaned.RemoveAt(cleaned.Count - 1);

            return string.Join("\r\n", cleaned);
        }

        /// <summary>格式化选区。</summary>
        public string FormatSelection(string text, string baseIndent = "")
        {
            var lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            var indentUnit = "    ";
            var indentLevel = 0;

            var result = new List<string>();
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("}")) indentLevel = Math.Max(0, indentLevel - 1);

                var indent = baseIndent + new string(' ', indentLevel * indentUnit.Length);
                result.Add(string.IsNullOrEmpty(trimmed) ? "" : indent + trimmed);

                int braceDelta = trimmed.Count(c => c == '{') - trimmed.Count(c => c == '}');
                if (braceDelta > 0) indentLevel += braceDelta;
                else if (braceDelta < 0) indentLevel = Math.Max(0, indentLevel + braceDelta);
            }

            return string.Join("\r\n", result);
        }

        /// <summary>在编辑器中格式化文档。</summary>
        public void FormatDocument(TextEditor editor)
        {
            if (editor?.Document == null) return;
            var original = editor.Document.Text;
            var formatted = FormatDocument(original);
            if (formatted != original)
                editor.Document.Text = formatted;
        }

        /// <summary>在编辑器中格式化选区。</summary>
        public void FormatSelection(TextEditor editor)
        {
            if (editor?.Document == null) return;
            var area = editor.TextArea;
            var segment = area.Selection.SurroundingSegment;
            if (segment == null || segment.Length == 0) { FormatDocument(editor); return; }

            var selectedText = editor.Document.GetText(segment);
            var formatted = FormatSelection(selectedText);
            editor.Document.Replace(segment.Offset, segment.Length, formatted);
        }

        private string ExtractIndent(string line)
        {
            var match = Regex.Match(line, @"^(\s*)");
            return match.Groups[1].Value;
        }

        private string GetIndentUnit(TextDocument doc)
        {
            // 简单返回4空格，未来可以从设置读取
            return "    ";
        }

        private string ReduceIndent(string indent, TextDocument doc)
        {
            var unit = GetIndentUnit(doc);
            if (indent.Length >= unit.Length)
                return indent.Substring(0, indent.Length - unit.Length);
            return "";
        }
    }
}
