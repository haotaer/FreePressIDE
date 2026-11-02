using System;
using System.Collections.Generic;

namespace FreePress.LispDebugger.Core
{
    /// <summary>一条符号引用：符号在当前或工作区某文件中的一次出现。</summary>
    public sealed class LispReference
    {
        public string Symbol { get; private set; }
        public string FilePath { get; private set; }
        public int Line { get; private set; }
        public int Column { get; private set; }
        public string LineText { get; private set; }

        /// <summary>该符号 token 在文本中的绝对偏移（用于精确替换/重命名）。</summary>
        public int Offset { get; private set; }

        /// <summary>该符号 token 的长度。</summary>
        public int Length { get; private set; }

        public LispReference(string symbol, string filePath, int line, int column,
            string lineText, int offset, int length)
        {
            Symbol = symbol ?? string.Empty;
            FilePath = filePath ?? string.Empty;
            Line = line;
            Column = column;
            LineText = lineText ?? string.Empty;
            Offset = offset;
            Length = length;
        }
    }

    /// <summary>
    /// 查找引用（Find All References）与重命名（Rename Symbol）核心。
    ///
    /// 对当前文件文本与工作区每个 .lsp 文件做 AutoLISP 符号级扫描，
    /// 忽略字符串字面量与注释，收集指定符号（函数/变量）的所有出现位置。
    /// AutoLISP 大小写不敏感，比较时统一忽略大小写。
    /// </summary>
    public static class LispReferenceSearcher
    {
        public static List<LispReference> FindReferences(
            string symbol,
            string currentPath,
            string currentText,
            LispWorkspaceIndex workspace)
        {
            List<LispReference> result = new List<LispReference>();
            if (string.IsNullOrEmpty(symbol))
            {
                return result;
            }

            if (!string.IsNullOrEmpty(currentText))
            {
                ScanText(currentPath ?? string.Empty, symbol, currentText, result);
            }

            if (workspace != null)
            {
                foreach (string path in workspace.Files)
                {
                    if (string.Equals(path, currentPath, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string text;
                    try
                    {
                        text = TextFileReader.Read(path).Text;
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (string.IsNullOrEmpty(text))
                    {
                        continue;
                    }
                    ScanText(path, symbol, text, result);
                }
            }

            return result;
        }

        /// <summary>只扫描一段文本内的符号引用（FilePath 为空），用于编辑器内重命名。</summary>
        public static List<LispReference> FindInText(string symbol, string text)
        {
            List<LispReference> result = new List<LispReference>();
            if (string.IsNullOrEmpty(symbol) || string.IsNullOrEmpty(text))
            {
                return result;
            }
            ScanText(string.Empty, symbol, text, result);
            return result;
        }

        /// <summary>判断是否为合法的 AutoLISP 符号名（重命名时校验新名）。</summary>
        public static bool IsValidSymbolName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }
            for (int i = 0; i < name.Length; i++)
            {
                if (!IsTokenChar(name[i]))
                {
                    return false;
                }
            }
            return true;
        }

        private static void ScanText(
            string filePath, string symbol, string text, List<LispReference> result)
        {
            int line = 1;
            int lineStart = 0;
            int i = 0;
            int n = text.Length;

            while (i < n)
            {
                char c = text[i];

                if (c == '\n')
                {
                    line++;
                    i++;
                    lineStart = i;
                    continue;
                }
                if (c == '\r')
                {
                    i++;
                    continue;
                }

                // 注释：分号到行尾
                if (c == ';')
                {
                    while (i < n && text[i] != '\n')
                    {
                        i++;
                    }
                    continue;
                }

                // 字符串字面量（含转义；跨行极少，安全处理）
                if (c == '"')
                {
                    i++;
                    while (i < n)
                    {
                        char sc = text[i];
                        if (sc == '\\')
                        {
                            i += 2;
                            continue;
                        }
                        if (sc == '"')
                        {
                            i++;
                            break;
                        }
                        if (sc == '\n')
                        {
                            line++;
                            i++;
                            lineStart = i;
                            break;
                        }
                        i++;
                    }
                    continue;
                }

                // 单引号引用 / 反引号 / 逗号：只跳符号本身，后面的符号照常识别
                if (c == '\'' || c == '`' || c == ',')
                {
                    i++;
                    continue;
                }

                if (IsTokenChar(c))
                {
                    int start = i;
                    while (i < n && IsTokenChar(text[i]))
                    {
                        i++;
                    }
                    string token = text.Substring(start, i - start);
                    if (string.Equals(token, symbol, StringComparison.OrdinalIgnoreCase))
                    {
                        int column = start - lineStart + 1;
                        string lineText = ExtractLine(text, lineStart, start, i);
                        result.Add(new LispReference(symbol, filePath, line, column,
                            lineText, start, i - start));
                    }
                    continue;
                }

                i++;
            }
        }

        private static bool IsTokenChar(char c)
        {
            if (c >= 'a' && c <= 'z')
            {
                return true;
            }
            if (c >= 'A' && c <= 'Z')
            {
                return true;
            }
            if (c >= '0' && c <= '9')
            {
                return true;
            }
            switch (c)
            {
                case '_': case '-': case '*': case '+': case '<': case '>':
                case '=': case '/': case '?': case '!': case ':': case '~':
                case '%': case '^': case '&': case '#': case '$':
                    return true;
                default:
                    return false;
            }
        }

        private static string ExtractLine(string text, int lineStart, int tokenStart, int tokenEnd)
        {
            int start = lineStart;
            int end = tokenStart;
            while (end < text.Length && text[end] != '\n')
            {
                end++;
            }
            string raw = text.Substring(start, end - start).Trim();
            return raw.Length > 90 ? raw.Substring(0, 90) + "…" : raw;
        }
    }
}
