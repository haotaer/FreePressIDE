using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FreePressIde.Dcl
{
    /// <summary>从 LISP 源码里提取出来的一段 DCL。</summary>
    public sealed class EmbeddedDcl
    {
        public string Name = string.Empty;          // 探测到的 dialog 名（可能为空）
        public string Source = string.Empty;        // 静态字符串拼出来的 DCL 文本
        public string FilePath = string.Empty;
        public int StartLine;
        public int EndLine;
        public int StaticLines;
        public int DynamicLines;
        public readonly List<string> DynamicSamples = new List<string>();

        /// <summary>提取结果是否完整（有动态行时预览是"部分还原"）。</summary>
        public bool IsComplete
        {
            get { return DynamicLines == 0; }
        }

        public string Title
        {
            get
            {
                string name = string.IsNullOrEmpty(Name) ? "(未命名)" : Name;
                return name + "  ·  行 " + StartLine + "-" + EndLine
                    + (IsComplete ? "  ·  完整" : "  ·  含动态 " + DynamicLines + " 行");
            }
        }

        public override string ToString()
        {
            return Title;
        }
    }

    /// <summary>
    /// 从 AutoLISP 里还原内嵌的 DCL。
    ///
    /// 项目里的写法是运行时把 DCL 一行行写进临时文件：
    /// <code>
    /// (write-line "free_circles_dialog : dialog {" f)
    /// (write-line "  label = \"孔径批量修改\";" f)
    /// ...
    /// (write-line (strcat ":toggle{key=\"" code "\";}") f)   ; ← 这一类是动态的
    /// </code>
    /// 静态字符串能完整还原；<c>strcat</c> 拼出来的行只能在预览里省略，
    /// 但要把"省略了几行、长什么样"如实报出来，否则用户会以为预览就是全部。
    /// </summary>
    public static class DclExtractor
    {
        private static readonly Regex DialogHeader = new Regex(
            @"^\s*([A-Za-z0-9_\-]+)?\s*:\s*dialog\s*\{", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static bool LooksLikeLisp(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".lsp" || ext == ".lisp" || ext == ".mnl" || ext == ".fas" || ext == ".vlx";
        }

        public static List<EmbeddedDcl> FromFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return new List<EmbeddedDcl>();
            }
            string text;
            try
            {
                text = File.ReadAllText(path, Encoding.UTF8);
            }
            catch
            {
                text = File.ReadAllText(path);
            }
            return FromLisp(text, path);
        }

        private struct WriteCall
        {
            public int Line;
            public string Text;      // 静态行内容；动态为 null
            public string Sample;    // 动态行的源码片段
        }

        public static List<EmbeddedDcl> FromLisp(string text, string filePath)
        {
            List<EmbeddedDcl> result = new List<EmbeddedDcl>();
            if (string.IsNullOrEmpty(text))
            {
                return result;
            }
            List<WriteCall> calls = ScanWriteLines(text);
            if (calls.Count == 0)
            {
                return result;
            }

            // 分组：遇到新的 dialog 头、或与上一行相隔太远（说明是另一段生成逻辑）就另起一段
            List<List<WriteCall>> groups = new List<List<WriteCall>>();
            List<WriteCall> current = null;
            bool currentHasDialog = false;
            int lastLine = -1000;
            for (int i = 0; i < calls.Count; i++)
            {
                WriteCall call = calls[i];
                bool header = call.Text != null && DialogHeader.IsMatch(call.Text);
                bool farAway = call.Line - lastLine > 60;
                if (current == null || (header && currentHasDialog) || farAway)
                {
                    current = new List<WriteCall>();
                    groups.Add(current);
                    currentHasDialog = false;
                }
                current.Add(call);
                if (header)
                {
                    currentHasDialog = true;
                }
                lastLine = call.Line;
            }

            for (int g = 0; g < groups.Count; g++)
            {
                List<WriteCall> group = groups[g];
                StringBuilder sb = new StringBuilder();
                EmbeddedDcl embedded = new EmbeddedDcl
                {
                    FilePath = filePath ?? string.Empty,
                    StartLine = group[0].Line,
                    EndLine = group[group.Count - 1].Line
                };
                for (int i = 0; i < group.Count; i++)
                {
                    WriteCall call = group[i];
                    if (call.Text == null)
                    {
                        embedded.DynamicLines++;
                        if (embedded.DynamicSamples.Count < 6 && !string.IsNullOrEmpty(call.Sample))
                        {
                            embedded.DynamicSamples.Add("行 " + call.Line + ": " + Trim(call.Sample, 100));
                        }
                        sb.Append("// 动态生成的行已省略（行 ").Append(call.Line).AppendLine("）");
                        continue;
                    }
                    embedded.StaticLines++;
                    sb.AppendLine(call.Text);
                    if (string.IsNullOrEmpty(embedded.Name))
                    {
                        Match match = DialogHeader.Match(call.Text);
                        if (match.Success && match.Groups[1].Success)
                        {
                            embedded.Name = match.Groups[1].Value;
                        }
                    }
                }
                embedded.Source = sb.ToString();
                if (!string.IsNullOrWhiteSpace(embedded.Source))
                {
                    result.Add(embedded);
                }
            }
            return result;
        }

        private static string Trim(string text, int max)
        {
            text = (text ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            return text.Length <= max ? text : text.Substring(0, max) + "…";
        }

        // ------------------------------------------------------------------
        // 扫描 (write-line "..." port)
        // ------------------------------------------------------------------

        private static List<WriteCall> ScanWriteLines(string text)
        {
            List<WriteCall> calls = new List<WriteCall>();
            int line = 1;
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '\n')
                {
                    line++;
                    i++;
                    continue;
                }
                // 行注释 ; ...
                if (c == ';' && !(i + 1 < text.Length && text[i + 1] == '|'))
                {
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                    }
                    continue;
                }
                // 块注释 ;| ... |;
                if (c == ';' && i + 1 < text.Length && text[i + 1] == '|')
                {
                    i += 2;
                    while (i + 1 < text.Length && !(text[i] == '|' && text[i + 1] == ';'))
                    {
                        if (text[i] == '\n')
                        {
                            line++;
                        }
                        i++;
                    }
                    i = Math.Min(text.Length, i + 2);
                    continue;
                }
                // 字符串：整段跳过，避免把注释符/括号当成语法
                if (c == '"')
                {
                    int dummy;
                    string value = ReadString(text, ref i, ref line, out dummy);
                    if (value == null)
                    {
                        break;
                    }
                    continue;
                }
                if (c == '(')
                {
                    int save = i;
                    int saveLine = line;
                    i++;
                    SkipWs(text, ref i, ref line);
                    string head = ReadSymbol(text, ref i);
                    if (head != null && string.Equals(head, "write-line", StringComparison.OrdinalIgnoreCase))
                    {
                        SkipWs(text, ref i, ref line);
                        WriteCall call = new WriteCall { Line = saveLine };
                        if (i < text.Length && text[i] == '"')
                        {
                            int start = i;
                            string literal = ReadString(text, ref i, ref line, out start);
                            if (literal == null)
                            {
                                i = save;
                                line = saveLine;
                                continue;
                            }
                            call.Text = literal;
                        }
                        else
                        {
                            // 动态表达式：跳到配对的右括号，仅留源码片段
                            int start = i;
                            SkipBalanced(text, ref i, ref line);
                            call.Text = null;
                            call.Sample = text.Substring(start, Math.Min(i - start, 160));
                        }
                        calls.Add(call);
                        continue;
                    }
                    i = save;
                    line = saveLine;
                    i++;
                    continue;
                }
                i++;
            }
            return calls;
        }

        private static void SkipWs(string text, ref int i, ref int line)
        {
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '\n')
                {
                    line++;
                    i++;
                    continue;
                }
                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }
                if (c == ';')
                {
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                    }
                    continue;
                }
                break;
            }
        }

        private static string ReadSymbol(string text, ref int i)
        {
            int start = i;
            while (i < text.Length)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c) || c == '(' || c == ')' || c == '"' || c == ';')
                {
                    break;
                }
                i++;
            }
            return i > start ? text.Substring(start, i - start) : null;
        }

        /// <summary>读一个 AutoLISP 字符串字面量，返回反转义后的内容；失败返回 null。</summary>
        private static string ReadString(string text, ref int i, ref int line, out int startOffset)
        {
            startOffset = i;
            if (i >= text.Length || text[i] != '"')
            {
                return null;
            }
            i++;
            StringBuilder sb = new StringBuilder();
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '\\' && i + 1 < text.Length)
                {
                    char next = text[i + 1];
                    switch (next)
                    {
                        case 'n': sb.Append('\n'); i += 2; continue;
                        case 't': sb.Append('\t'); i += 2; continue;
                        case 'r': sb.Append('\r'); i += 2; continue;
                        case '"': sb.Append('"'); i += 2; continue;
                        case '\\': sb.Append('\\'); i += 2; continue;
                        case 'e': sb.Append('\u001b'); i += 2; continue;
                        default:
                            sb.Append(next);
                            i += 2;
                            continue;
                    }
                }
                if (c == '"')
                {
                    i++;
                    return sb.ToString();
                }
                if (c == '\n')
                {
                    line++;
                }
                sb.Append(c);
                i++;
            }
            return null;
        }

        private static void SkipBalanced(string text, ref int i, ref int line)
        {
            int depth = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '"')
                {
                    int dummy;
                    if (ReadString(text, ref i, ref line, out dummy) == null)
                    {
                        return;
                    }
                    continue;
                }
                if (c == '\n')
                {
                    line++;
                    i++;
                    continue;
                }
                if (c == ';')
                {
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                    }
                    continue;
                }
                if (c == '(')
                {
                    depth++;
                    i++;
                    continue;
                }
                if (c == ')')
                {
                    depth--;
                    i++;
                    if (depth <= 0)
                    {
                        return;
                    }
                    continue;
                }
                i++;
            }
        }

        /// <summary>把内嵌 DCL 还原成一份独立 .dcl 文本（多段拼接，方便一次看全）。</summary>
        public static string BuildCombinedSource(IList<EmbeddedDcl> items)
        {
            if (items == null || items.Count == 0)
            {
                return string.Empty;
            }
            if (items.Count == 1)
            {
                return items[0].Source;
            }
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < items.Count; i++)
            {
                sb.Append("// ===== 提取自第 ").Append(items[i].StartLine)
                  .Append('-').Append(items[i].EndLine).AppendLine(" 行 =====");
                sb.AppendLine(items[i].Source);
            }
            return sb.ToString();
        }
    }
}
