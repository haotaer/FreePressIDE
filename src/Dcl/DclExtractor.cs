using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FreePressIde.Dcl
{
    /// <summary>内嵌 DCL 里的一行：记住它在原 .lsp 里的行号，写回时按行替换。</summary>
    public sealed class EmbeddedLine
    {
        public int Line;            // 在原 .lsp 中的 1-based 行号
        public string Text;         // DCL 行内容（动态行是 null）
        public bool Dynamic;        // 是否是 (strcat ...) 拼出来的（写回时保持原样）
        public string Stream;       // write-line 的第二个参数（文件变量名，通常是 f）
        public string Indent;       // 行首缩进
    }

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

        /// <summary>逐行信息（写回 .lsp 时按它定位；顺序与源码一致）。</summary>
        public readonly List<EmbeddedLine> Lines = new List<EmbeddedLine>();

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
            public string Stream;    // write-line 的文件变量（第二个参数）
            public string Indent;    // 行首缩进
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
                    embedded.Lines.Add(new EmbeddedLine
                    {
                        Line = call.Line,
                        Text = call.Text,
                        Dynamic = call.Text == null,
                        Stream = call.Stream,
                        Indent = call.Indent
                    });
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
                        WriteCall call = new WriteCall { Line = saveLine, Indent = LineIndent(text, save) };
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
                        // 第二个参数是文件变量（(write-line "..." f) 里的 f）。
                        // 写回 .lsp 时要沿用同一个变量名，否则会写到一个不存在的流上。
                        SkipWs(text, ref i, ref line);
                        string stream = ReadSymbol(text, ref i);
                        call.Stream = string.IsNullOrEmpty(stream) ? "f" : stream;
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

        /// <summary>取 offset 所在行的行首缩进（只取空白字符）。</summary>
        private static string LineIndent(string text, int offset)
        {
            int lineStart = offset;
            while (lineStart > 0 && text[lineStart - 1] != '\n')
            {
                lineStart--;
            }
            int end = lineStart;
            while (end < text.Length && (text[end] == ' ' || text[end] == '\t'))
            {
                end++;
            }
            return text.Substring(lineStart, end - lineStart);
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

        /// <summary>
        /// 把 <see cref="BuildCombinedSource"/> 拼出来的多段文本再切开（按分段注释），
        /// 用于"改完写回 lsp"时把每一段送回自己原来的位置。
        /// </summary>
        public static List<string> SplitCombinedSource(string combined, int expectedCount)
        {
            var parts = new List<string>();
            if (string.IsNullOrEmpty(combined))
            {
                return parts;
            }
            if (expectedCount <= 1)
            {
                parts.Add(combined);
                return parts;
            }
            string[] lines = combined.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            StringBuilder current = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.StartsWith("// =====", StringComparison.Ordinal))
                {
                    if (current.Length > 0)
                    {
                        parts.Add(current.ToString());
                        current.Length = 0;
                    }
                    continue;
                }
                current.AppendLine(lines[i]);
            }
            if (current.Length > 0)
            {
                parts.Add(current.ToString());
            }
            return parts;
        }

        /// <summary>
        /// 把改好的 DCL 写回 .lsp 里那一段 (write-line "...") 行。
        ///
        /// 只替换**静态行**：动态行（(strcat ...)）原样保留，因为它们依赖运行期变量，
        /// 设计器里看到的是省略后的版本，覆盖回去会把用户代码写坏。
        /// 新行数与静态行数不一致时：多出来的插在原来第一行静态行的位置，少的从尾部删。
        /// </summary>
        public static bool WriteBackToLisp(string lispText, EmbeddedDcl part, string newDcl,
            out string result, out string error)
        {
            result = null;
            error = null;
            if (string.IsNullOrEmpty(lispText))
            {
                error = "原 LISP 内容为空";
                return false;
            }
            if (part == null || part.Lines.Count == 0)
            {
                error = "没有记录到这一段的行信息（请重新从 LISP 提取一次）";
                return false;
            }

            List<string> newLines = SplitDclLines(newDcl);
            if (newLines.Count == 0)
            {
                error = "新的 DCL 是空的，未写回";
                return false;
            }

            List<EmbeddedLine> statics = new List<EmbeddedLine>();
            for (int i = 0; i < part.Lines.Count; i++)
            {
                if (!part.Lines[i].Dynamic)
                {
                    statics.Add(part.Lines[i]);
                }
            }
            if (statics.Count == 0)
            {
                error = "这一段全是动态拼接行，没有可替换的静态行";
                return false;
            }

            string stream = string.IsNullOrEmpty(statics[0].Stream) ? "f" : statics[0].Stream;
            string indent = statics[0].Indent ?? string.Empty;

            // 行号 → 是否静态行；同时记住第一行静态行（插入点）
            HashSet<int> staticRows = new HashSet<int>();
            for (int i = 0; i < statics.Count; i++)
            {
                staticRows.Add(statics[i].Line);
            }
            int insertBefore = statics[0].Line;

            string[] lines = lispText.Split('\n');
            var sb = new StringBuilder();
            bool inserted = false;
            for (int i = 0; i < lines.Length; i++)
            {
                int row = i + 1;
                string tail = lines[i].EndsWith("\r", StringComparison.Ordinal) ? "\r" : string.Empty;
                if (row == insertBefore && !inserted)
                {
                    inserted = true;
                    for (int k = 0; k < newLines.Count; k++)
                    {
                        sb.Append(MakeWriteLine(newLines[k], indent, stream)).Append(tail).Append('\n');
                    }
                }
                if (staticRows.Contains(row))
                {
                    continue;   // 原静态行被新内容替换掉
                }
                sb.Append(lines[i]).Append('\n');
            }
            if (!inserted)
            {
                error = "找不到插入位置（原文件行号可能已经变化），未写回";
                return false;
            }
            // Split('\n') 会在末尾多出一个空元素，拼回去时把最后一个换行去掉
            if (sb.Length > 0 && sb[sb.Length - 1] == '\n')
            {
                sb.Length--;
            }
            result = sb.ToString();
            return true;
        }

        /// <summary>把一个 DCL 文本拆成行（去掉空行尾和"动态行已省略"这类说明注释）。</summary>
        private static List<string> SplitDclLines(string dcl)
        {
            List<string> lines = new List<string>();
            if (string.IsNullOrEmpty(dcl))
            {
                return lines;
            }
            string[] raw = dcl.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < raw.Length; i++)
            {
                string line = raw[i];
                string trimmed = line.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }
                // 预览时给动态行插的占位注释，不能写回源码
                if (trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }
                // 多段拼接时的分段注释
                if (trimmed.StartsWith("// =====", StringComparison.Ordinal))
                {
                    continue;
                }
                lines.Add(line.TrimEnd());
            }
            return lines;
        }

        private static string MakeWriteLine(string content, string indent, string stream)
        {
            string escaped = (content ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
            return indent + "(write-line \"" + escaped + "\" " + stream + ")";
        }
    }
}
