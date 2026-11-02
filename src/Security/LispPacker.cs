using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using FreePress.LispDebugger.Core;

namespace FreePressIde.Security
{
    /// <summary>AutoLISP 保护等级（数字越大越激进，功能风险也越大）。</summary>
    public enum LispProtectionLevel
    {
        /// <summary>只去注释、去空行。100% 等价，只是不好读。</summary>
        Comments = 1,

        /// <summary>去注释 + 压缩空白（代码区折叠多余空格，字符串原样保留）。</summary>
        Compact = 2,

        /// <summary>再叠加形参改名（AST 驱动，只改不被引用的形参）。</summary>
        Symbols = 3
    }

    public sealed class LispPackResult
    {
        public bool Success;
        public string OutputPath;
        public string Message;
        public int DefunCount;
        public int RenamedSymbols;
        public long OriginalBytes;
        public long OutputBytes;

        public double Ratio
        {
            get { return OriginalBytes > 0 ? (double)OutputBytes / OriginalBytes : 0; }
        }
    }

    /// <summary>
    /// AutoLISP 源码保护。
    ///
    /// 分级思路（对标 BuildVLX 的做法：LISP 交付最终是 VLX/FAS，源码本身不该裸奔）：
    ///   1 注释：剥掉 ; 注释与空行 —— 语义零风险；
    ///   2 压缩：再把代码区的缩进/多余空格折叠（字符串与注释里的内容逐字节保留）；
    ///   3 符号：把 defun 的形参改名成 _p1/_p2…，且**跳过任何在引号表达式里出现过的名字**
    ///           （否则 (mapcar 'a lst) 这类引用会断）。
    ///
    /// 每一级都会做一次"可验证等价"检查 —— 见 <see cref="Verify"/>：
    ///   解析无错、defun 名字集合一致、字符串字面量序列完全一致。
    /// 这三条过了，才认为产物可用；否则拒绝写文件。
    /// </summary>
    public static class LispPacker
    {
        public static LispPackResult ProtectFile(string sourcePath, string outputPath, LispProtectionLevel level)
        {
            var result = new LispPackResult { OutputPath = outputPath };
            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
            {
                result.Message = "源文件不存在：" + sourcePath;
                return result;
            }
            try
            {
                string original = File.ReadAllText(sourcePath, DetectEncoding(sourcePath));
                result.OriginalBytes = new FileInfo(sourcePath).Length;

                string packed = Protect(original, level, out result.RenamedSymbols);
                if (packed == null)
                {
                    result.Message = "保护处理失败";
                    return result;
                }

                string error;
                if (!Verify(original, packed, out error))
                {
                    result.Message = "产物未通过等价校验，已取消写文件：" + error;
                    return result;
                }

                string dir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(outputPath, packed, new UTF8Encoding(false));

                result.Success = true;
                result.OutputBytes = new FileInfo(outputPath).Length;
                result.DefunCount = CountDefuns(original);
                result.Message = "完成：defun " + result.DefunCount + " 个"
                    + (result.RenamedSymbols > 0 ? "，改名形参 " + result.RenamedSymbols + " 个" : "")
                    + "，体积 " + result.OriginalBytes + " → " + result.OutputBytes + " 字节";
            }
            catch (Exception ex)
            {
                result.Message = ex.GetType().Name + ": " + ex.Message;
            }
            return result;
        }

        /// <summary>只处理字符串，不落盘（自测用）。</summary>
        public static string Protect(string text, LispProtectionLevel level, out int renamedSymbols)
        {
            renamedSymbols = 0;
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }
            string result = StripComments(text);
            if (level >= LispProtectionLevel.Compact)
            {
                result = CompactWhitespace(result);
            }
            if (level >= LispProtectionLevel.Symbols)
            {
                result = RenameParameters(result, out renamedSymbols);
            }
            return result;
        }

        // ------------------------------------------------------------------
        // 1) 去注释
        // ------------------------------------------------------------------

        /// <summary>剥掉 ; 行注释并删除纯空行；字符串内的 ; 不动。</summary>
        public static string StripComments(string text)
        {
            var output = new StringBuilder(text.Length);
            bool inString = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    output.Append(c);
                    if (c == '\\' && i + 1 < text.Length)
                    {
                        output.Append(text[i + 1]);
                        i++;
                        continue;
                    }
                    if (c == '"')
                    {
                        inString = false;
                    }
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    output.Append(c);
                    continue;
                }
                if (c == ';')
                {
                    // 吞到行尾（保留换行，别把两行粘成一行）
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                    }
                    if (i < text.Length)
                    {
                        output.Append('\n');
                    }
                    continue;
                }
                output.Append(c);
            }

            // 去掉只剩空白的行
            string[] lines = output.ToString().Replace("\r\n", "\n").Split('\n');
            var kept = new StringBuilder(text.Length);
            foreach (string line in lines)
            {
                string trimmed = line.TrimEnd();
                if (trimmed.Length == 0)
                {
                    continue;
                }
                kept.Append(trimmed).Append('\n');
            }
            return kept.ToString();
        }

        // ------------------------------------------------------------------
        // 2) 压缩空白（只动代码区）
        // ------------------------------------------------------------------

        /// <summary>
        /// 代码区里：换行变空格、连续空白压成一个、括号两侧空白去掉；
        /// 字符串里的内容一个字节都不动。这样既缩小体积，又不会把 token 粘一起。
        /// </summary>
        public static string CompactWhitespace(string text)
        {
            var output = new StringBuilder(text.Length);
            bool inString = false;
            bool pendingSpace = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    output.Append(c);
                    if (c == '\\' && i + 1 < text.Length)
                    {
                        output.Append(text[i + 1]);
                        i++;
                        continue;
                    }
                    if (c == '"')
                    {
                        inString = false;
                    }
                    continue;
                }
                if (c == '"')
                {
                    if (pendingSpace && output.Length > 0 && NeedsSpace(output[output.Length - 1], '"'))
                    {
                        output.Append(' ');
                    }
                    pendingSpace = false;
                    inString = true;
                    output.Append(c);
                    continue;
                }
                if (char.IsWhiteSpace(c))
                {
                    pendingSpace = true;
                    continue;
                }
                if (c == '(' || c == ')')
                {
                    // 括号两侧不留空格
                    pendingSpace = false;
                    output.Append(c);
                    continue;
                }
                if (pendingSpace && output.Length > 0 && NeedsSpace(output[output.Length - 1], c))
                {
                    output.Append(' ');
                }
                pendingSpace = false;
                output.Append(c);
            }
            return output.ToString().Trim() + "\n";
        }

        private static bool NeedsSpace(char previous, char next)
        {
            if (previous == '(' || previous == '\'')
            {
                return false;
            }
            if (next == ')' || next == '(')
            {
                return false;
            }
            return true;
        }

        // ------------------------------------------------------------------
        // 3) 形参改名（AST 驱动）
        // ------------------------------------------------------------------

        private static readonly Regex DefunRegex = new Regex(
            @"\(\s*defun\s+([^\s()]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// 把各 defun 的形参改成 _p1/_p2…
        /// 只改"在 defun 内部被当成变量引用"的位置；任何在引号形式里出现过的名字都不改，
        /// 全局函数名也不改 —— 这一条是安全底线。
        /// </summary>
        public static string RenameParameters(string text, out int renamed)
        {
            renamed = 0;
            LispParseResult parsed = LispParser.Parse(text);
            if (parsed.Diagnostics.Count > 0)
            {
                // 语法都不完整就别动符号了，原样返回（由 Verify 决定是否拒绝）
                return text;
            }

            var protectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in DefunNames(text))
            {
                protectedNames.Add(name);
            }
            foreach (string name in CollectQuotedAtoms(parsed))
            {
                protectedNames.Add(name);
            }

            var edits = new List<KeyValuePair<int, KeyValuePair<int, string>>>();
            int counter = 0;
            foreach (LispNode node in parsed.TopLevel)
            {
                // AutoLISP 的 defun 形状：(defun 名字 (形参 / 局部变量) 体...)
                // 所以 children[1] 是名字、children[2] 才是形参表 —— 这一点搞错就会
                // 一个形参都改不到（曾经就是这样，测试才发现）。
                if (node.Kind != LispNodeKind.List || node.Children.Count < 4)
                {
                    continue;
                }
                LispNode head = node.Children[0];
                if (head.Atom == null || !string.Equals(head.Atom, "defun", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                LispNode paramList = node.Children[2];
                if (paramList.Kind != LispNodeKind.List || paramList.Children.Count == 0)
                {
                    continue;
                }

                var renameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                bool afterSeparator = false;
                foreach (LispNode param in paramList.Children)
                {
                    if (param.Kind != LispNodeKind.Atom || string.IsNullOrEmpty(param.Atom))
                    {
                        continue;
                    }
                    // "/" 是"形参 / 局部变量"的分隔符，不是变量名
                    if (param.Atom == "/" || param.Atom == "&")
                    {
                        afterSeparator = true;
                        continue;
                    }
                    if (param.Quoted || protectedNames.Contains(param.Atom))
                    {
                        continue;
                    }
                    counter++;
                    renameMap[param.Atom] = (afterSeparator ? "_l" : "_p") + counter;
                }
                if (renameMap.Count == 0)
                {
                    continue;
                }

                // 形参声明处 + 函数体都要替换
                CollectAtomEdits(paramList, paramList.End, renameMap, edits, protectedNames);
                for (int i = 3; i < node.Children.Count; i++)
                {
                    CollectAtomEdits(node.Children[i], node.End, renameMap, edits, protectedNames);
                }
                renamed += renameMap.Count;
            }

            if (edits.Count == 0)
            {
                return text;
            }

            // 从后往前替换，保证偏移不被打乱
            edits.Sort((a, b) => b.Key.CompareTo(a.Key));
            var builder = new StringBuilder(text);
            foreach (var edit in edits)
            {
                int start = edit.Key;
                int length = edit.Value.Key;
                string replacement = edit.Value.Value;
                if (start < 0 || start + length > builder.Length)
                {
                    continue;
                }
                builder.Remove(start, length);
                builder.Insert(start, replacement);
            }
            return builder.ToString();
        }

        private static void CollectAtomEdits(LispNode node, int limit,
            Dictionary<string, string> renameMap,
            List<KeyValuePair<int, KeyValuePair<int, string>>> edits,
            HashSet<string> protectedNames)
        {
            if (node == null || node.Start > limit)
            {
                return;
            }
            if (node.Kind == LispNodeKind.Atom && !node.Quoted && node.Atom != null
                && !protectedNames.Contains(node.Atom))
            {
                string replacement;
                if (renameMap.TryGetValue(node.Atom, out replacement))
                {
                    int length = node.End - node.Start;
                    if (length > 0)
                    {
                        edits.Add(new KeyValuePair<int, KeyValuePair<int, string>>(
                            node.Start, new KeyValuePair<int, string>(length, replacement)));
                    }
                }
            }
            foreach (LispNode child in node.Children)
            {
                CollectAtomEdits(child, limit, renameMap, edits, protectedNames);
            }
        }

        private static IEnumerable<string> CollectQuotedAtoms(LispParseResult parsed)
        {
            var names = new List<string>();
            var stack = new Stack<LispNode>();
            foreach (LispNode node in parsed.TopLevel)
            {
                stack.Push(node);
            }
            while (stack.Count > 0)
            {
                LispNode node = stack.Pop();
                if (node.Quoted && node.Kind == LispNodeKind.Atom && !string.IsNullOrEmpty(node.Atom))
                {
                    names.Add(node.Atom);
                }
                // (quote xxx) 形式
                if (node.Kind == LispNodeKind.List && node.Children.Count > 0
                    && node.Children[0].Atom != null
                    && string.Equals(node.Children[0].Atom, "quote", StringComparison.OrdinalIgnoreCase))
                {
                    for (int i = 1; i < node.Children.Count; i++)
                    {
                        if (node.Children[i].Atom != null)
                        {
                            names.Add(node.Children[i].Atom);
                        }
                    }
                }
                foreach (LispNode child in node.Children)
                {
                    stack.Push(child);
                }
            }
            return names;
        }

        private static IEnumerable<string> DefunNames(string text)
        {
            var names = new List<string>();
            foreach (Match match in DefunRegex.Matches(text ?? string.Empty))
            {
                if (match.Groups.Count > 1)
                {
                    names.Add(match.Groups[1].Value);
                }
            }
            return names;
        }

        public static int CountDefuns(string text)
        {
            return DefunRegex.Matches(text ?? string.Empty).Count;
        }

        // ------------------------------------------------------------------
        // 等价校验
        // ------------------------------------------------------------------

        /// <summary>
        /// 判断保护后的代码和原文"功能等价"。三条硬指标：
        ///   1. 都能解析且没有新增诊断；
        ///   2. defun 名字集合完全一致（不然命令就丢了）；
        ///   3. 字符串字面量序列完全一致（不然提示语/编码/文件名会变）。
        /// 通过返回 true；否则 error 里写第一条失败原因。
        /// </summary>
        public static bool Verify(string original, string packed, out string error)
        {
            error = null;
            LispParseResult before = LispParser.Parse(original ?? string.Empty);
            LispParseResult after = LispParser.Parse(packed ?? string.Empty);
            if (after.Diagnostics.Count > before.Diagnostics.Count)
            {
                error = "保护后语法诊断变多（" + before.Diagnostics.Count + " → "
                    + after.Diagnostics.Count + "）";
                return false;
            }

            var namesBefore = new HashSet<string>(DefunNames(original), StringComparer.OrdinalIgnoreCase);
            var namesAfter = new HashSet<string>(DefunNames(packed), StringComparer.OrdinalIgnoreCase);
            if (!namesBefore.SetEquals(namesAfter))
            {
                var missing = new List<string>();
                foreach (string name in namesBefore)
                {
                    if (!namesAfter.Contains(name))
                    {
                        missing.Add(name);
                    }
                }
                error = "定义丢失：" + string.Join(", ", missing.ToArray());
                return false;
            }

            List<string> stringsBefore = ExtractStrings(original);
            List<string> stringsAfter = ExtractStrings(packed);
            if (stringsBefore.Count != stringsAfter.Count)
            {
                error = "字符串常量数量变化（" + stringsBefore.Count + " → " + stringsAfter.Count + "）";
                return false;
            }
            for (int i = 0; i < stringsBefore.Count; i++)
            {
                if (!string.Equals(stringsBefore[i], stringsAfter[i], StringComparison.Ordinal))
                {
                    error = "第 " + (i + 1) + " 个字符串常量被改动";
                    return false;
                }
            }

            // 结构指纹：括号骨架必须逐节点一致。
            // 这一条能抓到"把 / 当成变量改名""少写一个右括号""列表被拍平"这类
            // 只看名字和字符串发现不了的破坏。
            string shapeBefore = StructuralSignature(before);
            string shapeAfter = StructuralSignature(after);
            if (!string.Equals(shapeBefore, shapeAfter, StringComparison.Ordinal))
            {
                int at = 0;
                int limit = Math.Min(shapeBefore.Length, shapeAfter.Length);
                while (at < limit && shapeBefore[at] == shapeAfter[at])
                {
                    at++;
                }
                error = "括号结构在偏移 " + at + " 处发生变化（形参/分隔符被改坏？）";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 只看"骨架"的指纹：列表写成 (…)，原子/字符串统一写 #。
        /// 保序、保嵌套深度、保每个列表的子节点数量。
        /// </summary>
        public static string StructuralSignature(LispParseResult parsed)
        {
            var builder = new StringBuilder();
            if (parsed == null)
            {
                return string.Empty;
            }
            foreach (LispNode node in parsed.TopLevel)
            {
                AppendShape(node, builder);
            }
            return builder.ToString();
        }

        private static void AppendShape(LispNode node, StringBuilder builder)
        {
            if (node == null)
            {
                return;
            }
            if (node.Kind != LispNodeKind.List)
            {
                builder.Append('#');
                return;
            }
            builder.Append('(');
            foreach (LispNode child in node.Children)
            {
                AppendShape(child, builder);
            }
            builder.Append(')');
        }

        /// <summary>按出现顺序抽出所有 "..." 字面量（含引号，\ 转义原样保留）。</summary>
        public static List<string> ExtractStrings(string text)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(text))
            {
                return list;
            }
            int i = 0;
            while (i < text.Length)
            {
                if (text[i] != '"')
                {
                    i++;
                    continue;
                }
                int start = i;
                i++;
                while (i < text.Length)
                {
                    if (text[i] == '\\')
                    {
                        i += 2;
                        continue;
                    }
                    if (text[i] == '"')
                    {
                        i++;
                        break;
                    }
                    i++;
                }
                int end = Math.Min(i, text.Length);
                list.Add(text.Substring(start, end - start));
            }
            return list;
        }

        /// <summary>
        /// 读 AutoLISP 源码：优先按 UTF-8（带不带 BOM 都行），失败退回 GB18030。
        /// 中文注释在 GBK 的老文件里很常见，读错会写出乱码。
        /// </summary>
        public static Encoding DetectEncoding(string path)
        {
            try
            {
                byte[] head = new byte[3];
                using (FileStream stream = File.OpenRead(path))
                {
                    int read = stream.Read(head, 0, 3);
                    if (read == 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF)
                    {
                        return new UTF8Encoding(true);
                    }
                }
                byte[] bytes = File.ReadAllBytes(path);
                try
                {
                    new UTF8Encoding(false, true).GetString(bytes);
                    return new UTF8Encoding(false);
                }
                catch
                {
                    return Encoding.GetEncoding("GB18030");
                }
            }
            catch
            {
                return new UTF8Encoding(false);
            }
        }
    }
}
