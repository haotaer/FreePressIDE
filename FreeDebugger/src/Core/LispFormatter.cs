using System;
using System.Collections.Generic;
using System.Text;

namespace FreePress.LispDebugger.Core
{
    /// <summary>
    /// AutoLISP 缩进与格式化。格式化按括号深度统一缩进（2 空格），
    /// 保留空行、行注释内容，并且不修改多行字符串和块注释内部的文本。
    /// </summary>
    public static class LispFormatter
    {
        public const int IndentWidth = 2;

        /// <summary>
        /// 计算在指定光标位置换行后应使用的缩进列（0-based）。
        /// 返回 -1 表示当前位置在字符串/块注释内，不建议自动缩进。
        /// </summary>
        public static int GetIndent(string text, int position)
        {
            if (text == null)
            {
                text = string.Empty;
            }

            if (position < 0) position = 0;
            if (position > text.Length) position = text.Length;

            int depth;
            bool inString;
            int blockLevel;
            Scan(text, 0, position, out depth, out inString, out blockLevel);

            if (inString || blockLevel > 0)
            {
                return -1;
            }

            int lineStart = text.LastIndexOf('\n', Math.Max(0, position - 1));
            lineStart = lineStart < 0 ? 0 : lineStart + 1;

            // 统计本行开头连续右括号，用来提前减少缩进。
            int closerCount = 0;
            int i = position;
            int lineEnd = text.IndexOf('\n', position);
            if (lineEnd < 0) lineEnd = text.Length;
            while (i < lineEnd && char.IsWhiteSpace(text[i]))
            {
                i++;
            }
            while (i < lineEnd && text[i] == ')')
            {
                closerCount++;
                i++;
                while (i < lineEnd && (text[i] == ' ' || text[i] == '\t'))
                {
                    i++;
                }
            }

            int indent = (depth - closerCount) * IndentWidth;
            if (indent < 0)
            {
                indent = 0;
            }
            return indent;
        }

        /// <summary>
        /// 对整个文档重新缩进。newLine 为 null 时保持原有换行风格。
        /// </summary>
        public static string Format(string text, string newLine)
        {
            if (text == null)
            {
                return string.Empty;
            }

            string normalized = TextFileReader.NormalizeNewLines(text);
            string actualNewLine = newLine ?? "\n";

            string[] lines = normalized.Split('\n');
            StringBuilder sb = new StringBuilder(normalized.Length + 64);
            int depth = 0;
            bool inString = false;
            int blockLevel = 0;

            for (int index = 0; index < lines.Length; index++)
            {
                string line = lines[index];
                bool insideMultiLine = inString || blockLevel > 0;

                string content = line;
                if (!insideMultiLine)
                {
                    content = line.TrimEnd(' ', '\t');
                    if (content.Trim().Length == 0)
                    {
                        content = string.Empty;
                    }
                    else
                    {
                        string trimmed = content.TrimStart(' ', '\t');
                        int closers = CountLeadingClosers(trimmed);
                        int indent = (depth - closers) * IndentWidth;
                        if (indent < 0) indent = 0;
                        content = new string(' ', indent) + trimmed;
                    }
                }

                sb.Append(content);
                if (index < lines.Length - 1)
                {
                    sb.Append(actualNewLine);
                }

                ScanLine(line, ref depth, ref inString, ref blockLevel);
            }

            return sb.ToString();
        }

        public static string ToggleLineComments(string text, int selectionStart, int selectionEnd, out int newSelectionStart, out int newSelectionEnd)
        {
            newSelectionStart = selectionStart;
            newSelectionEnd = selectionEnd;
            if (text == null)
            {
                return string.Empty;
            }

            int startLine = GetLineIndex(text, selectionStart);
            int endLine = GetLineIndex(text, Math.Max(selectionStart, selectionEnd - 1));
            string[] lines = TextFileReader.NormalizeNewLines(text).Split('\n');

            bool allCommented = true;
            for (int line = startLine; line <= endLine && line < lines.Length; line++)
            {
                if (lines[line].Trim().Length > 0 && !lines[line].TrimStart().StartsWith(";", StringComparison.Ordinal))
                {
                    allCommented = false;
                    break;
                }
            }

            for (int line = startLine; line <= endLine && line < lines.Length; line++)
            {
                string original = lines[line];
                if (original.Trim().Length == 0)
                {
                    continue;
                }

                int indent = 0;
                while (indent < original.Length && (original[indent] == ' ' || original[indent] == '\t'))
                {
                    indent++;
                }

                if (allCommented)
                {
                    string trimmed = original.Substring(indent);
                    if (trimmed.StartsWith("; ", StringComparison.Ordinal))
                    {
                        lines[line] = original.Substring(0, indent) + trimmed.Substring(2);
                    }
                    else if (trimmed.StartsWith(";", StringComparison.Ordinal))
                    {
                        lines[line] = original.Substring(0, indent) + trimmed.Substring(1);
                    }
                }
                else
                {
                    lines[line] = original.Substring(0, indent) + "; " + original.Substring(indent);
                }
            }

            string result = string.Join("\n", lines);
            if (selectionStart == selectionEnd)
            {
                int lineStart = GetLineStartOffset(result, startLine);
                newSelectionStart = newSelectionEnd = lineStart;
            }
            else
            {
                newSelectionStart = GetLineStartOffset(result, startLine);
                int endLineStart = GetLineStartOffset(result, endLine);
                newSelectionEnd = endLineStart + (lines[Math.Min(endLine, lines.Length - 1)] ?? string.Empty).Length;
            }
            return result;
        }

        private static int CountLeadingClosers(string trimmed)
        {
            int count = 0;
            int i = 0;
            while (i < trimmed.Length)
            {
                if (trimmed[i] == ')')
                {
                    count++;
                    i++;
                }
                else if (trimmed[i] == ' ' || trimmed[i] == '\t')
                {
                    i++;
                }
                else
                {
                    break;
                }
            }
            return count;
        }

        private static void Scan(string text, int start, int end, out int depth, out bool inString, out int blockLevel)
        {
            depth = 0;
            inString = false;
            blockLevel = 0;

            int i = start;
            while (i < end)
            {
                char c = text[i];
                if (inString)
                {
                    if (c == '\\')
                    {
                        i += 2;
                        continue;
                    }
                    if (c == '"')
                    {
                        inString = false;
                    }
                    i++;
                    continue;
                }

                if (blockLevel > 0)
                {
                    if (i + 1 < end && c == ';' && text[i + 1] == '|')
                    {
                        blockLevel++;
                        i += 2;
                        continue;
                    }
                    if (i + 1 < end && c == '|' && text[i + 1] == ';')
                    {
                        blockLevel--;
                        i += 2;
                        continue;
                    }
                    i++;
                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                    i++;
                    continue;
                }

                if (c == ';')
                {
                    if (i + 1 < end && text[i + 1] == '|')
                    {
                        blockLevel = 1;
                        i += 2;
                        continue;
                    }

                    while (i < end && text[i] != '\n')
                    {
                        i++;
                    }
                    continue;
                }

                if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth--;
                    if (depth < 0) depth = 0;
                }
                i++;
            }
        }

        private static void ScanLine(string line, ref int depth, ref bool inString, ref int blockLevel)
        {
            int i = 0;
            while (i < line.Length)
            {
                char c = line[i];
                if (inString)
                {
                    if (c == '\\')
                    {
                        i += 2;
                        continue;
                    }
                    if (c == '"')
                    {
                        inString = false;
                    }
                    i++;
                    continue;
                }

                if (blockLevel > 0)
                {
                    if (i + 1 < line.Length && c == ';' && line[i + 1] == '|')
                    {
                        blockLevel++;
                        i += 2;
                        continue;
                    }
                    if (i + 1 < line.Length && c == '|' && line[i + 1] == ';')
                    {
                        blockLevel--;
                        i += 2;
                        continue;
                    }
                    i++;
                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                    i++;
                    continue;
                }

                if (c == ';')
                {
                    if (i + 1 < line.Length && line[i + 1] == '|')
                    {
                        blockLevel = 1;
                        i += 2;
                        continue;
                    }
                    break;
                }

                if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth--;
                    if (depth < 0) depth = 0;
                }
                i++;
            }
        }

        private static int GetLineIndex(string text, int position)
        {
            int line = 0;
            int limit = Math.Min(position, text.Length);
            for (int i = 0; i < limit; i++)
            {
                if (text[i] == '\n') line++;
            }
            return line;
        }

        private static int GetLineStartOffset(string text, int line)
        {
            int current = 0;
            int offset = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (current == line)
                {
                    return offset;
                }
                if (text[i] == '\n')
                {
                    current++;
                    offset = i + 1;
                }
            }
            return offset;
        }
    }
}
