using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace FreePress.Debugger.Core
{
    /// <summary>
    /// 文件格式识别与 FAS/VLX 结构检查。只读取公开的文件头/模块表，
    /// 不尝试反编译 FAS 字节码。
    /// </summary>
    public static class LispFileInspector
    {
        private static Encoding _gbk;
        private static Encoding _latin1;

        public static LispFileInfo Inspect(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("文件路径不能为空。", "path");
            }

            FileInfo fi = new FileInfo(path);
            if (!fi.Exists)
            {
                throw new FileNotFoundException("文件不存在：" + path, path);
            }

            byte[] bytes = File.ReadAllBytes(path);
            LispFileInfo info = new LispFileInfo
            {
                Path = fi.FullName,
                FileName = fi.Name,
                Extension = fi.Extension,
                Size = bytes.Length
            };

            LispFileKind kind = DetectKind(bytes, info.Extension);
            info.Kind = kind;

            if (bytes.Length == 0)
            {
                info.Notes.Add("文件为空。");
            }

            switch (kind)
            {
                case LispFileKind.Lsp:
                    ReadText(info, bytes);
                    break;
                case LispFileKind.Fas:
                    ParseFas(info, bytes);
                    break;
                case LispFileKind.Vlx:
                    ParseVlx(info, bytes);
                    break;
                default:
                    info.Notes.Add("无法识别文件格式。支持 .lsp、.fas、.vlx。");
                    break;
            }

            string mismatch = info.FormatMismatchNote;
            if (!string.IsNullOrEmpty(mismatch))
            {
                info.Notes.Add(mismatch);
            }

            return info;
        }

        /// <summary>只做文本解码，不解析结构。供 UI 预览使用。</summary>
        public static string ReadPreviewText(string path, int maxChars)
        {
            TextFileContent content = TextFileReader.Read(path);
            string text = content.Text ?? string.Empty;
            if (maxChars > 0 && text.Length > maxChars)
            {
                return text.Substring(0, maxChars);
            }
            return text;
        }

        private static void ReadText(LispFileInfo info, byte[] bytes)
        {
            TextFileContent content = TextFileReader.Decode(bytes);
            info.Text = content.Text;
            info.EncodingName = content.EncodingName;
            info.HasBom = content.HasBom;
            info.Check = CheckText(content.Text, false);
            info.LineCount = info.Check.LineCount;
        }

        /// <summary>
        /// 完整检查：结构检查（括号/字符串/特殊形式参数）+ 语义检查（内置函数与用户函数调用的
        /// 参数个数、重复定义等），并把两边的诊断合并去重。
        /// 注意：checkUnknownFunctions 默认 false，因为单个文件里的跨文件函数（如 Free_CmdBegin）
        /// 会被误判为未知；需要查未知函数时显式传 true。
        /// </summary>
        public static LispCheckResult CheckText(string text, bool checkUnknownFunctions)
        {
            LispCheckResult check = LispSyntaxChecker.Check(text);
            if (string.IsNullOrEmpty(text))
            {
                return check;
            }

            LispAnalysisResult analysis = LispAnalyzer.Analyze(text, null, checkUnknownFunctions);
            MergeDiagnostics(check, analysis.Diagnostics);
            MergeFunctions(check, analysis.Functions);
            return check;
        }

        private static void MergeDiagnostics(LispCheckResult check, List<LispDiagnostic> extra)
        {
            if (extra == null || extra.Count == 0)
            {
                return;
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < check.Diagnostics.Count; i++)
            {
                seen.Add(DiagnosticKey(check.Diagnostics[i]));
            }

            bool added = false;
            for (int i = 0; i < extra.Count; i++)
            {
                LispDiagnostic d = extra[i];
                if (d == null || !seen.Add(DiagnosticKey(d)))
                {
                    continue;
                }
                check.Diagnostics.Add(d);
                added = true;
            }

            if (added)
            {
                check.Diagnostics.Sort(delegate(LispDiagnostic a, LispDiagnostic b)
                {
                    int c = a.Line.CompareTo(b.Line);
                    if (c != 0) return c;
                    c = a.Column.CompareTo(b.Column);
                    if (c != 0) return c;
                    return a.Severity.CompareTo(b.Severity);
                });
            }
        }

        private static string DiagnosticKey(LispDiagnostic d)
        {
            return (d.Code ?? string.Empty) + "|" + d.Line + "|" + d.Column + "|" + (d.Message ?? string.Empty);
        }

        /// <summary>补齐语义分析里发现、但结构检查器没登记的函数，保证“自定义函数个数”一致。</summary>
        private static void MergeFunctions(LispCheckResult check, List<LispFunctionDefinition> functions)
        {
            if (functions == null || functions.Count == 0)
            {
                return;
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < check.Functions.Count; i++)
            {
                seen.Add(check.Functions[i].Name ?? string.Empty);
            }

            for (int i = 0; i < functions.Count; i++)
            {
                LispFunctionDefinition def = functions[i];
                if (def == null || string.IsNullOrEmpty(def.Name) || !seen.Add(def.Name))
                {
                    continue;
                }
                check.Functions.Add(new LispFunctionInfo
                {
                    Name = def.Name,
                    Line = def.Line,
                    Column = def.Column,
                    IsCommand = def.IsCommand
                });
            }

            check.Functions.Sort(delegate(LispFunctionInfo a, LispFunctionInfo b)
            {
                int c = a.Line.CompareTo(b.Line);
                if (c != 0) return c;
                return a.Column.CompareTo(b.Column);
            });
        }

        private static LispFileKind DetectKind(byte[] bytes, string extension)
        {
            string ext = (extension ?? string.Empty).ToLowerInvariant();

            if (StartsWithAscii(bytes, "VRTLIB-"))
            {
                return LispFileKind.Vlx;
            }

            int fasSignature = FindFasSignatureInFirstBytes(bytes, 32);
            if (fasSignature >= 0 && HasFasHeaderFields(bytes, fasSignature))
            {
                return LispFileKind.Fas;
            }

            if (ext == ".lsp" || ext == ".lisp" || ext == ".mnl")
            {
                return LispFileKind.Lsp;
            }

            if (ext == ".fas")
            {
                return LispFileKind.Fas;
            }

            if (ext == ".vlx")
            {
                return LispFileKind.Vlx;
            }

            if (LooksLikeText(bytes))
            {
                return LispFileKind.Lsp;
            }

            return LispFileKind.Unknown;
        }

        private static void ParseFas(LispFileInfo info, byte[] bytes)
        {
            info.EncodingName = "二进制";
            int signature = FindFasSignatureInFirstBytes(bytes, 64);
            if (signature < 0)
            {
                info.Notes.Add("没有找到 FAS4-FILE 文件头；文件可能已损坏，或不是 FAS 格式。");
                return;
            }

            info.FasVersion = GetFasVersionAt(bytes, signature);
            info.Notes.Add("FAS 文件头位于偏移 " + signature.ToString(CultureInfo.InvariantCulture) + "。");

            int pos = signature + 9; // 跳过 FAS4-FILE
            while (pos < bytes.Length && bytes[pos] != '\r' && bytes[pos] != '\n')
            {
                pos++;
            }
            SkipCrLfAndSpaces(bytes, ref pos);

            for (int i = 0; i < 3; i++)
            {
                int value;
                if (!TryReadDecimal(bytes, ref pos, out value))
                {
                    break;
                }
                info.FasHeaderValues.Add(value);
                SkipCrLfAndSpaces(bytes, ref pos);
            }

            if (info.FasHeaderValues.Count > 0)
            {
                StringBuilder sb = new StringBuilder("FAS 头字段：");
                for (int i = 0; i < info.FasHeaderValues.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(info.FasHeaderValues[i].ToString(CultureInfo.InvariantCulture));
                }
                info.Notes.Add(sb.ToString());
            }
            else
            {
                info.Notes.Add("FAS 文件头中的数字字段无法解析。");
            }

            LispModuleInfo module = new LispModuleInfo
            {
                Index = 0,
                Name = Path.GetFileNameWithoutExtension(info.FileName),
                Offset = signature,
                Size = bytes.Length - signature,
                HasFasHeader = true,
                FasVersion = info.FasVersion
            };
            info.Modules.Add(module);
        }

        private static void ParseVlx(LispFileInfo info, byte[] bytes)
        {
            info.EncodingName = "二进制 / GBK 模块名";
            if (StartsWithAscii(bytes, "VRTLIB-1"))
            {
                info.VlxVersion = "VRTLIB-1";
            }
            else if (StartsWithAscii(bytes, "VRTLIB-"))
            {
                info.VlxVersion = "VRTLIB（未知子版本）";
            }
            else
            {
                info.VlxVersion = "未知";
            }

            if (!StartsWithAscii(bytes, "VRTLIB-"))
            {
                info.Notes.Add("没有找到 VRTLIB- 文件头；文件可能已损坏，或不是 VLX 格式。");
            }

            List<int> signatures = FindFasSignatures(bytes);
            int nameLimit = signatures.Count > 0 ? signatures[0] : bytes.Length;
            List<string> names = ExtractFasNames(bytes, nameLimit);
            if (names.Count == 0 && nameLimit < bytes.Length)
            {
                names = ExtractFasNames(bytes, bytes.Length);
            }
            for (int i = 0; i < names.Count; i++)
            {
                info.VlxLoadList.Add(names[i]);
            }

            int trailer = FindVlxTrailer(bytes);
            for (int i = 0; i < signatures.Count; i++)
            {
                int offset = signatures[i];
                int end = i + 1 < signatures.Count ? signatures[i + 1] : (trailer > offset ? trailer : bytes.Length);
                LispModuleInfo module = new LispModuleInfo
                {
                    Index = i,
                    Offset = offset,
                    Size = Math.Max(0, end - offset),
                    HasFasHeader = true,
                    FasVersion = GetFasVersionAt(bytes, offset),
                    EmbeddedName = FindEmbeddedModuleName(bytes, offset) ?? string.Empty
                };

                if (i < names.Count)
                {
                    module.Name = names[i];
                }
                else
                {
                    module.Name = module.EmbeddedName;
                }
                info.Modules.Add(module);
            }

            // 如果模块数少于名称数，尝试用模块头中的大写名称做匹配，补上更准确的名称。
            if (signatures.Count != names.Count)
            {
                for (int i = 0; i < info.Modules.Count; i++)
                {
                    LispModuleInfo module = info.Modules[i];
                    for (int j = 0; j < names.Count; j++)
                    {
                        if (string.Equals(NormalizeName(names[j]), NormalizeName(module.EmbeddedName), StringComparison.OrdinalIgnoreCase))
                        {
                            module.Name = names[j];
                            break;
                        }
                    }
                }
            }

            if (signatures.Count == 0)
            {
                info.Notes.Add("未在 VLX 中找到 FAS4 模块；可能是旧版 VLX、空包或加密格式。");
            }
            else
            {
                info.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                    "找到 {0} 个 FAS 模块，加载列表中有 {1} 个名称。", signatures.Count, names.Count));
            }

            if (signatures.Count != names.Count)
            {
                info.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                    "模块数与名称数不一致，模块名称按顺序或模块头名称匹配，可能不完整。"));
            }
        }

        private static List<string> ExtractFasNames(byte[] bytes, int limit)
        {
            List<string> names = new List<string>();
            int i = 0;
            int end = Math.Min(bytes.Length, Math.Max(0, limit));
            while (i < end)
            {
                if (bytes[i] != '(')
                {
                    i++;
                    continue;
                }

                int p = i + 1;
                SkipSpaces(bytes, ref p);
                if (!MatchAsciiIgnoreCase(bytes, p, ":fas"))
                {
                    i++;
                    continue;
                }
                p += 4;
                SkipSpaces(bytes, ref p);
                if (p >= bytes.Length || bytes[p] != '"')
                {
                    i++;
                    continue;
                }
                p++;

                int start = p;
                bool closed = false;
                while (p < bytes.Length)
                {
                    if (bytes[p] == '\\' && p + 1 < bytes.Length)
                    {
                        p += 2;
                        continue;
                    }
                    if (bytes[p] == '"')
                    {
                        closed = true;
                        break;
                    }
                    p++;
                }

                if (closed && p > start)
                {
                    names.Add(DecodeModuleName(bytes, start, p - start));
                }
                i = closed ? p + 1 : p;
            }
            return names;
        }

        private static List<int> FindFasSignatures(byte[] bytes)
        {
            List<int> result = new List<int>();
            for (int i = 0; i + 9 <= bytes.Length; i++)
            {
                if (bytes[i] != 'F')
                {
                    continue;
                }
                if (IsFasSignatureAt(bytes, i))
                {
                    result.Add(i);
                    i += 8;
                }
            }
            return result;
        }

        private static int FindFasSignatureInFirstBytes(byte[] bytes, int count)
        {
            if (bytes.Length < 9)
            {
                return -1;
            }

            int limit = Math.Min(bytes.Length - 9, Math.Max(0, count));
            for (int i = 0; i <= limit; i++)
            {
                if (IsFasSignatureAt(bytes, i))
                {
                    return i;
                }
            }
            return -1;
        }

        private static bool IsFasSignatureAt(byte[] bytes, int i)
        {
            if (i < 0 || i + 9 > bytes.Length)
            {
                return false;
            }
            return bytes[i] == 'F'
                && bytes[i + 1] == 'A'
                && bytes[i + 2] == 'S'
                && bytes[i + 3] >= (byte)'2'
                && bytes[i + 3] <= (byte)'9'
                && bytes[i + 4] == '-'
                && bytes[i + 5] == 'F'
                && bytes[i + 6] == 'I'
                && bytes[i + 7] == 'L'
                && bytes[i + 8] == 'E';
        }

        private static string GetFasVersionAt(byte[] bytes, int offset)
        {
            if (offset + 4 <= bytes.Length)
            {
                return Encoding.ASCII.GetString(bytes, offset, 4);
            }
            return "FAS";
        }

        private static bool HasFasHeaderFields(byte[] bytes, int signature)
        {
            int pos = signature + 9;
            while (pos < bytes.Length && bytes[pos] != '\r' && bytes[pos] != '\n')
            {
                pos++;
            }
            if (pos >= bytes.Length)
            {
                return false;
            }

            if (bytes[pos] == '\r' && pos + 1 < bytes.Length && bytes[pos + 1] == '\n')
            {
                pos += 2;
            }
            else
            {
                pos++;
            }

            while (pos < bytes.Length && (bytes[pos] == ' ' || bytes[pos] == '\t'))
            {
                pos++;
            }

            if (pos >= bytes.Length || bytes[pos] < (byte)'0' || bytes[pos] > (byte)'9')
            {
                return false;
            }

            while (pos < bytes.Length && bytes[pos] >= (byte)'0' && bytes[pos] <= (byte)'9')
            {
                pos++;
            }
            return true;
        }

        private static int FindVlxTrailer(byte[] bytes)
        {
            int start = Math.Max(0, bytes.Length - 64);
            for (int i = bytes.Length - 8; i >= start; i--)
            {
                if (MatchAscii(bytes, i, "VRTLIB-1") && IsZeroTail(bytes, i + 8))
                {
                    return i;
                }
            }
            return -1;
        }

        private static bool IsZeroTail(byte[] bytes, int start)
        {
            for (int i = start; i < bytes.Length; i++)
            {
                if (bytes[i] != 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static string FindEmbeddedModuleName(byte[] bytes, int signatureOffset)
        {
            int min = Math.Max(0, signatureOffset - 128);
            for (int i = signatureOffset - 3; i >= min; i--)
            {
                if (bytes[i] != 0x32 || bytes[i + 1] != 0x05)
                {
                    continue;
                }

                int length = bytes[i + 2];
                if (length <= 0 || length > 100 || i + 3 + length + 3 > bytes.Length)
                {
                    continue;
                }

                int after = i + 3 + length;
                if (bytes[after] != '\r' || bytes[after + 1] != '\n' || bytes[after + 2] != ' ')
                {
                    continue;
                }

                return DecodeModuleName(bytes, i + 3, length);
            }
            return null;
        }

        private static string NormalizeName(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (!char.IsWhiteSpace(c) && c != '_' && c != '-')
                {
                    sb.Append(char.ToUpperInvariant(c));
                }
            }
            return sb.ToString();
        }

        private static bool TryReadDecimal(byte[] bytes, ref int pos, out int value)
        {
            value = 0;
            int start = pos;
            long n = 0;
            while (pos < bytes.Length && bytes[pos] >= (byte)'0' && bytes[pos] <= (byte)'9')
            {
                n = n * 10 + (bytes[pos] - (byte)'0');
                if (n > int.MaxValue)
                {
                    n = int.MaxValue;
                }
                pos++;
            }
            if (pos == start)
            {
                return false;
            }
            value = (int)n;
            return true;
        }

        private static void SkipCrLfAndSpaces(byte[] bytes, ref int pos)
        {
            while (pos < bytes.Length)
            {
                byte b = bytes[pos];
                if (b == '\r' || b == '\n' || b == ' ' || b == '\t')
                {
                    pos++;
                    continue;
                }
                break;
            }
        }

        private static void SkipSpaces(byte[] bytes, ref int pos)
        {
            while (pos < bytes.Length && (bytes[pos] == ' ' || bytes[pos] == '\t' || bytes[pos] == '\r' || bytes[pos] == '\n'))
            {
                pos++;
            }
        }

        private static bool LooksLikeText(byte[] bytes)
        {
            int limit = Math.Min(bytes.Length, 4096);
            for (int i = 0; i < limit; i++)
            {
                if (bytes[i] == 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool StartsWithAscii(byte[] bytes, string text)
        {
            return MatchAscii(bytes, 0, text);
        }

        private static bool MatchAscii(byte[] bytes, int offset, string text)
        {
            if (offset < 0 || offset + text.Length > bytes.Length)
            {
                return false;
            }
            for (int i = 0; i < text.Length; i++)
            {
                if (bytes[offset + i] != (byte)text[i])
                {
                    return false;
                }
            }
            return true;
        }

        private static bool MatchAsciiIgnoreCase(byte[] bytes, int offset, string text)
        {
            if (offset < 0 || offset + text.Length > bytes.Length)
            {
                return false;
            }
            for (int i = 0; i < text.Length; i++)
            {
                char a = char.ToUpperInvariant((char)bytes[offset + i]);
                char b = char.ToUpperInvariant(text[i]);
                if (a != b)
                {
                    return false;
                }
            }
            return true;
        }

        private static string DecodeModuleName(byte[] bytes, int offset, int count)
        {
            if (count <= 0)
            {
                return string.Empty;
            }

            // 新版 VLX 可能使用 UTF-8 存储模块名；旧版通常是 GBK。
            // GBK 中文通常不是合法的 UTF-8，因此先严格尝试 UTF-8 不会破坏旧文件。
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes, offset, count).Trim();
            }
            catch (DecoderFallbackException)
            {
                return DecodeGbk(bytes, offset, count);
            }
        }

        private static string DecodeGbk(byte[] bytes, int offset, int count)
        {
            if (count <= 0)
            {
                return string.Empty;
            }
            try
            {
                return GetGbk().GetString(bytes, offset, count).Trim();
            }
            catch (Exception)
            {
                try
                {
                    return GetLatin1().GetString(bytes, offset, count).Trim();
                }
                catch (Exception)
                {
                    return string.Empty;
                }
            }
        }

        private static Encoding GetGbk()
        {
            if (_gbk == null)
            {
                try
                {
                    _gbk = Encoding.GetEncoding(936);
                }
                catch (Exception)
                {
                    _gbk = GetLatin1();
                }
            }
            return _gbk;
        }

        private static Encoding GetLatin1()
        {
            if (_latin1 == null)
            {
                try
                {
                    _latin1 = Encoding.GetEncoding(28591);
                }
                catch (Exception)
                {
                    _latin1 = Encoding.UTF8;
                }
            }
            return _latin1;
        }
    }
}
