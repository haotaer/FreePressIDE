using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using FreePressIde.Dcl;

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>一个已加载的 Fdcl/ODCL 项目。</summary>
    internal sealed class FdclProjectInfo
    {
        public string Key;              // 项目键名（默认 = 文件名去扩展名）
        public string RequestedPath;    // LSP 传进来的路径
        public string LoadedPath;       // 实际读取的文件（可能是同名文本旁路）
        public string Format;           // dcl / xml / lsp-dcl / fdcl / odcl-binary
        public FdclDocument Doc = new FdclDocument();
        public readonly List<string> Symbols = new List<string>();   // "Proj/Form"、"Proj/Form/Tile"
        public readonly List<string> Warnings = new List<string>();
        /// <summary>导入时保留的原始流（dcl-Project-Export 输出的裸 CArchive），供再导出。</summary>
        public byte[] RawBytes;
        /// <summary>项目图片表（属性 135 图标、PictureBox 图片都从这里取）。</summary>
        public Dictionary<int, OdclPictures.Picture> Pictures = new Dictionary<int, OdclPictures.Picture>();
    }

    /// <summary>
    /// ODCL / DCL / Fdcl 项目加载器。
    ///
    /// 关键事实：ODCL Studio 的 .odcl 是私有编码容器（文件头 "akz"+版本号），
    /// 不是 XML，也不是 zip/deflate。原 OdclConverter 按 XML 解析必然得到 0 个对话框。
    ///
    /// 因此这里采用「文本旁路优先 + 二进制探测」策略：
    ///   1) 同名 .fdcl / .dcl / .xml / .lsp 存在时优先加载（老项目零改码迁移）；
    ///   2) 真正的 .dcl（DCL 文本）/ .lsp（内嵌 write-line DCL）/ Fdcl XML 直接解析；
    ///   3) 二进制 .odcl 尝试解压；失败则抛出带 magic/版本/声明尺寸的精确诊断。
    /// </summary>
    internal static class FdclProjectLoader
    {
        private static readonly string[] SidecarExtensions = { ".fdcl", ".dcl", ".xml", ".lsp" };

        public static FdclProjectInfo Load(string requestedPath, string keyName, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(requestedPath))
            {
                error = "未指定项目文件路径";
                return null;
            }

            string path = ResolvePath(requestedPath);
            if (path == null)
            {
                error = "找不到项目文件：" + requestedPath;
                return null;
            }

            var info = new FdclProjectInfo
            {
                RequestedPath = requestedPath,
                LoadedPath = path,
                Key = string.IsNullOrEmpty(keyName) ? DeriveKey(path) : keyName
            };

            // FDB1：IDE 编译出来的二进制 FDCL（可压缩/加密），优先于 ODCL 探测
            if (FdclBinary.IsBinaryFile(path))
            {
                string json;
                string fdbWhy;
                if (!FdclBinary.TryReadFile(path, FdclBinary.PasswordFromEnvironment(), out json, out fdbWhy))
                {
                    error = "无法读取二进制 FDCL：" + Path.GetFileName(path) + "\n  " + fdbWhy;
                    return null;
                }
                info.LoadedPath = path;
                info.Format = "fdcl-binary";
                info.RawBytes = File.ReadAllBytes(path);
                info.Doc = FdclJsonReader.Parse(json);
                if (info.Doc.Dialogs.Count == 0)
                {
                    error = "二进制 FDCL 里没有对话框：" + path;
                    return null;
                }
                info.Warnings.Add("已读取 FDB1 二进制 FDCL（" + FdclBinary.Describe(info.RawBytes) + "）");
                BuildSymbols(info);
                return Finish(info, error);
            }

            // 文本旁路：同目录下同名的 .fdcl / .dcl / .xml / .lsp
            string sidecar = FindSidecar(path);
            if (sidecar != null)
            {
                info.LoadedPath = sidecar;
                info.Warnings.Add("使用文本旁路：" + Path.GetFileName(sidecar)
                                  + "（原文件 " + Path.GetFileName(path) + " 未解析）");
                path = sidecar;
            }

            byte[] head = ReadHead(path, 4096);
            bool binary = LooksBinary(head);

            if (binary)
            {
                // 1) 真实二进制解析（MFC CArchive 流）
                OdclArchiveReader.Project parsed;
                string parseWhy;
                if (OdclArchiveReader.TryRead(path, out parsed, out parseWhy)
                    && parsed != null && parsed.Forms.Count > 0)
                {
                    info.LoadedPath = path;
                    info.Format = "odcl-binary";
                    info.Doc = OdclArchiveReader.ToDocument(parsed, path);
                    info.Pictures = parsed.Pictures;
                    foreach (string picWarn in parsed.PictureWarnings) info.Warnings.Add(picWarn);
                    info.Warnings.Add("二进制 .odcl 已按 ODCL 结构解析：" + parsed.Forms.Count + " 个表单，"
                                      + parsed.Pictures.Count + " 张图片");
                    BuildSymbols(info);
                    return Finish(info, error);
                }
                info.Warnings.Add("二进制解析未完成：" + parseWhy + "，改用骨架");

                string decoded;
                string why;
                if (OdclBinary.TryDecodeToText(path, out decoded, out why))
                {
                    info.LoadedPath = path;
                    info.Format = "odcl-binary(decoded)";
                    info.Warnings.Add("二进制 .odcl 已成功解码");
                    FillFromText(info, decoded, path, ref error);
                    return Finish(info, error);
                }

                error = "无法解析二进制 .odcl：" + Path.GetFileName(path) + "\n"
                        + "  " + parseWhy + "\n"
                        + "  处理办法：把同名文本定义放到同目录，兼容层会自动优先使用——\n"
                        + "    " + Path.GetFileNameWithoutExtension(path) + ".dcl   （DCL 文本）\n"
                        + "    " + Path.GetFileNameWithoutExtension(path) + ".fdcl  （Fdcl 设计器格式）\n"
                        + "    " + Path.GetFileNameWithoutExtension(path) + ".xml   （ODCL XML）";
                return null;
            }

            string text;
            try { text = ReadText(path); }
            catch (Exception ex)
            {
                error = "读取文件失败：" + ex.Message;
                return null;
            }

            FillFromText(info, text, path, ref error);
            return Finish(info, error);
        }

        /// <summary>
        /// 从内存字节加载项目（dcl-Project-Import / fdcl:project-import 的落地实现）。
        /// 支持三种输入：
        ///   1. .odcl 的 akz 容器字节（我们自己的新版 dcl-Project-Export 输出）；
        ///   2. dcl-Project-Export 的裸 CArchive 流（ODCL 官方导出）；
        ///   3. 明文本（ODCL Project 文本版 v9 / fdcl XML / DCL / 内嵌 DCL 的 LSP）。
        /// </summary>
        public static FdclProjectInfo LoadFromBytes(byte[] bytes, string keyName, string label, out string error)
        {
            error = null;
            if (bytes == null || bytes.Length == 0)
            {
                error = "项目数据为空";
                return null;
            }

            var info = new FdclProjectInfo
            {
                RequestedPath = label,
                LoadedPath = label,
                Key = string.IsNullOrEmpty(keyName) ? "Imported" : keyName,
                RawBytes = bytes
            };

            byte[] head = new byte[Math.Min(bytes.Length, 4096)];
            Buffer.BlockCopy(bytes, 0, head, 0, head.Length);

            if (FdclBinary.IsBinary(bytes))
            {
                string json;
                string fdbWhy;
                if (!FdclBinary.TryRead(bytes, FdclBinary.PasswordFromEnvironment(), out json, out fdbWhy))
                {
                    error = "无法读取内置的二进制 FDCL：" + fdbWhy;
                    return null;
                }
                info.Format = "fdcl-binary(bytes)";
                info.Doc = FdclJsonReader.Parse(json);
                if (info.Doc.Dialogs.Count == 0)
                {
                    error = "内置二进制 FDCL 里没有对话框";
                    return null;
                }
                info.Warnings.Add("内置 FDB1 数据已解析：" + FdclBinary.Describe(bytes));
                BuildSymbols(info);
                return Finish(info, error);
            }

            if (!LooksBinary(head))
            {
                string text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
                string trimmed = text.TrimStart(' ', '\r', '\n', '\t');
                if (IsLegacyPlainProject(trimmed))
                {
                    error = "这是旧版明文项目格式（首行 \"<产品名> Project\"，v9 行式文本），"
                          + "兼容层暂未实现明文反序列化；请用 dcl-Project-Export 的 base64 二进制流，"
                          + "或改用 fdcl XML / DCL 文本。";
                    return null;
                }
                FillFromText(info, text, label, ref error);
                if (error != null) return null;
                info.Format = info.Format ?? "text";
                return Finish(info, error);
            }

            OdclArchiveReader.Project parsed;
            string why, kind;
            if (OdclArchiveReader.TryReadBytes(bytes, out parsed, out why, out kind)
                && parsed != null && parsed.Forms.Count > 0)
            {
                info.Format = "odcl-binary(" + kind + ")";
                info.Doc = OdclArchiveReader.ToDocument(parsed, label);
                info.Pictures = parsed.Pictures;
                foreach (string w in parsed.PictureWarnings) info.Warnings.Add(w);
                info.Warnings.Add("内置项目数据已解析（" + kind + "）：" + parsed.Forms.Count + " 个表单，"
                                  + parsed.Pictures.Count + " 张图片");
                BuildSymbols(info);
                return Finish(info, error);
            }

            error = "无法解析内置项目数据：" + why;
            return null;
        }

        /// <summary>
        /// 旧版明文项目识别：首行为「&lt;产品名&gt; Project」，且产品名里带 DCL。
        /// 只看结构特征（首行词形 + 是否含 DCL 标识），不硬编码任何厂商名称。
        /// </summary>
        private static bool IsLegacyPlainProject(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            int nl = text.IndexOf('\n');
            string first = (nl > 0 ? text.Substring(0, nl) : text).Trim();
            if (first.Length == 0 || first.Length > 64) return false;
            return first.EndsWith(" Project", StringComparison.OrdinalIgnoreCase)
                   && first.IndexOf("DCL", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static FdclProjectInfo Finish(FdclProjectInfo info, string error)
        {
            if (error != null) return null;
            if (info.Doc == null || info.Doc.Dialogs.Count == 0)
            {
                return info; // 由调用方决定：没有对话框也允许绑定项目键
            }
            return info;
        }

        private static void FillFromText(FdclProjectInfo info, string text, string path, ref string error)
        {
            if (string.IsNullOrEmpty(text))
            {
                error = "文件内容为空：" + path;
                return;
            }

            string trimmed = text.TrimStart('\uFEFF', ' ', '\r', '\n', '\t');

            // 0) IDE 设计器保存的 .fdcl JSON（以前 CAD 运行时只认 XML/DCL，读 .fdcl 会全是 0 对话框）
            if (trimmed.StartsWith("{", StringComparison.Ordinal))
            {
                info.Format = "fdcl-json";
                info.Doc = FdclJsonReader.Parse(trimmed);
                if (info.Doc.Dialogs.Count == 0)
                    error = "FDCL JSON 里没有对话框：" + path;
                else
                    BuildSymbols(info);
                return;
            }

            // 1) Fdcl / ODCL XML
            if (trimmed.StartsWith("<", StringComparison.Ordinal))
            {
                info.Format = "xml";
                info.Doc = OdclConverter.ConvertFromXml(text);
                if (info.Doc.Dialogs.Count == 0)
                    error = "XML 中没有找到 Dialog/Form 节点：" + path;
                else
                    BuildSymbols(info);
                return;
            }

            // 2) 纯 DCL 文本
            if (LooksLikeDcl(trimmed))
            {
                info.Format = "dcl";
                info.Doc = FdclUiBuilder.FromDclText(text);
                if (info.Doc.Dialogs.Count == 0)
                    error = "DCL 解析后没有任何 dialog 定义：" + path;
                else
                    BuildSymbols(info);
                return;
            }

            // 3) LSP 里内嵌的 DCL（write-line 拼出来的那种）
            string embedded = OdclConverter.ExtractDclFromLsp(text);
            if (!string.IsNullOrEmpty(embedded) && LooksLikeDcl(embedded))
            {
                info.Format = "lsp-dcl";
                info.Doc = FdclUiBuilder.FromDclText(embedded);
                if (info.Doc.Dialogs.Count == 0)
                    error = "从 LSP 中提取到 DCL 片段，但解析不出 dialog：" + path;
                else
                {
                    info.Warnings.Add("对话框定义来自 LSP 内嵌 DCL，动态拼接的行无法还原");
                    BuildSymbols(info);
                }
                return;
            }

            error = "无法识别的项目文件格式：" + path
                    + "\n  支持的格式：DCL 文本、Fdcl/ODCL XML、LSP 内嵌 DCL";
        }

        /// <summary>生成 Proj/Form、Proj/Form/Tile 符号表，供 LISP 侧 set 绑定。</summary>
        private static void BuildSymbols(FdclProjectInfo info)
        {
            int formIndex = 0;
            foreach (FdclControl dialog in info.Doc.Dialogs)
            {
                formIndex++;
                string formName = dialog.Name;
                if (string.IsNullOrEmpty(formName))
                    formName = dialog.GetText("name") ?? ("Form" + formIndex);
                dialog.Name = formName;

                string formPath = info.Key + "/" + formName;
                info.Symbols.Add(formPath);
                CollectTileSymbols(dialog, formPath, info.Symbols);
            }
        }

        private static void CollectTileSymbols(FdclControl control, string prefix, List<string> into)
        {
            if (control == null) return;
            if (!string.IsNullOrEmpty(control.Key))
                into.Add(prefix + "/" + control.Key);
            foreach (FdclControl child in control.Children)
                CollectTileSymbols(child, prefix, into);
        }

        // ---------- 路径与文本处理 ----------

        public static string ResolvePath(string requested)
        {
            if (string.IsNullOrEmpty(requested)) return null;
            string path = requested.Trim().Trim('"');
            try { path = Environment.ExpandEnvironmentVariables(path); } catch { }

            if (File.Exists(path)) return Path.GetFullPath(path);

            // 没有扩展名：按候选扩展名依次找
            if (string.IsNullOrEmpty(Path.GetExtension(path)))
            {
                string[] candidates = { ".odcl", ".fdcl", ".fdb", ".dcl", ".xml", ".odcl.lsp", ".lsp" };
                foreach (string ext in candidates)
                {
                    if (File.Exists(path + ext)) return Path.GetFullPath(path + ext);
                }
            }

            // 相对路径：按当前图纸目录再试一次
            try
            {
                var doc = AcApp.DocumentManager.MdiActiveDocument;
                if (doc != null && !Path.IsPathRooted(path))
                {
                    string dir = Path.GetDirectoryName(doc.Name);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        string combined = Path.Combine(dir, path);
                        if (File.Exists(combined)) return Path.GetFullPath(combined);
                    }
                }
            }
            catch { }

            return null;
        }

        private static string FindSidecar(string path)
        {
            string basePath = path;
            if (basePath.EndsWith(".odcl.lsp", StringComparison.OrdinalIgnoreCase))
                basePath = basePath.Substring(0, basePath.Length - 9);
            else
                basePath = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty,
                                        Path.GetFileNameWithoutExtension(path));

            if (path.EndsWith(".odcl", StringComparison.OrdinalIgnoreCase))
            {
                foreach (string ext in SidecarExtensions)
                {
                    string candidate = basePath + ext;
                    if (File.Exists(candidate) && !IsBinaryFile(candidate))
                        return candidate;
                }
            }
            return null;
        }

        private static bool IsBinaryFile(string path)
        {
            try { return LooksBinary(ReadHead(path, 512)); }
            catch { return false; }
        }

        internal static string DeriveKey(string path)
        {
            string name = Path.GetFileName(path);
            if (name.EndsWith(".odcl.lsp", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - 9);
            else
                name = Path.GetFileNameWithoutExtension(name);
            return name;
        }

        public static byte[] ReadHead(string path, int count)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                int n = (int)Math.Min(count, fs.Length);
                byte[] buffer = new byte[n];
                int read = 0;
                while (read < n)
                {
                    int r = fs.Read(buffer, read, n - read);
                    if (r <= 0) break;
                    read += r;
                }
                if (read == n) return buffer;
                byte[] exact = new byte[read];
                Array.Copy(buffer, exact, read);
                return exact;
            }
        }

        public static bool LooksBinary(byte[] head)
        {
            if (head == null || head.Length == 0) return false;
            if (head.Length >= 4 && head[0] == 0x61 && head[1] == 0x6B && head[2] == 0x7A) return true; // "akz"
            int control = 0;
            int n = Math.Min(head.Length, 512);
            for (int i = 0; i < n; i++)
            {
                byte b = head[i];
                if (b == 0) return true;
                if (b < 9 || (b > 13 && b < 32)) control++;
            }
            return control * 20 > n; // 超过 5% 控制字符即视为二进制
        }

        public static string ReadText(string path)
        {
            return ReadTextFromBytes(File.ReadAllBytes(path));
        }

        public static string ReadTextFromBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return string.Empty;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch
            {
                try { return Encoding.GetEncoding("GB18030").GetString(bytes); }
                catch { return Encoding.Default.GetString(bytes); }
            }
        }

        public static bool LooksLikeDcl(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string lower = text.ToLowerInvariant();
            return (lower.Contains(": dialog") || lower.Contains(":dialog"))
                   && (lower.Contains("{") || lower.Contains(": row") || lower.Contains(": edit_box"));
        }
    }

    /// <summary>
    /// ODCL .odcl 二进制容器探测。
    ///
    /// 实测样本（InitForm.odcl / HZQB.odcl / FilterConverter.odcl）：
    ///   0..3   61 6B 7A 03   "akz" + 版本 3
    ///   4..7   解压后大小（LE32）
    ///   8..11  校验值（LE32，样本间不同）
    ///   12..   高熵数据流（固定前缀 06 E2 93，样本间仅第 4 字节不同）
    ///
    /// 已知 deflate / zlib / gzip 在所有偏移上都解不出来，属于 ODCL 私有编码。
    /// 这里保留探测与「万一能解」的解压尝试，不能解时给出可读诊断。
    /// </summary>
    internal static class OdclBinary
    {
        /// <summary>ODCL .odcl 容器里的数据流是「逐字节 XOR 0x7E 后再 zlib」。</summary>
        private const byte XorKey = 0x7E;

        public static bool IsOdclContainer(byte[] head)
        {
            return head != null && head.Length >= 12
                   && head[0] == 0x61 && head[1] == 0x6B && head[2] == 0x7A;
        }

        public static string Describe(byte[] head)
        {
            if (!IsOdclContainer(head)) return "不是 ODCL 二进制容器";
            int declared = head[4] | (head[5] << 8) | (head[6] << 16) | (head[7] << 24);
            return string.Format("ODCL 二进制项目：magic=akz, 版本={0}, 声明解压后={1} 字节", head[3], declared);
        }

        /// <summary>解密 + 解压，拿到 .odcl 内部序列化流。</summary>
        public static bool TryDecodePayload(byte[] all, out byte[] payload, out string why)
        {
            payload = null;
            why = null;
            if (!IsOdclContainer(all))
            {
                why = "文件头不是 ODCL 容器（前 3 字节应为 61 6B 7A）";
                return false;
            }

            int declared = all[4] | (all[5] << 8) | (all[6] << 16) | (all[7] << 24);
            const int start = 12;
            var cipher = new byte[all.Length - start];
            for (int i = 0; i < cipher.Length; i++) cipher[i] = (byte)(all[start + i] ^ XorKey);

            // zlib 头 2 字节（78 9C ...），先跳过；个别文件没有头就按裸 deflate 再试一次
            int[] skips = { 2, 0 };
            for (int s = 0; s < skips.Length; s++)
            {
                byte[] data = Inflate(cipher, skips[s]);
                if (data == null || data.Length < 16) continue;
                if (declared > 0 && Math.Abs(data.Length - declared) > 4) continue;
                payload = data;
                why = string.Format("XOR 0x7E + zlib 解码成功，{0} 字节", data.Length);
                return true;
            }

            why = Describe(all) + "；已按 XOR 0x7E 解密，但 zlib 解压未得到声明长度";
            return false;
        }

        /// <summary>
        /// 把裸 CArchive 流重新封成 .odcl 的 akz 容器（SaveAs / fdcl:project-saveas 用）。
        /// 实测格式（InitForm.odcl 等真实文件）：
        ///   61 6B 7A | 03 | U32 解压长度 | U32 Adler32(压缩并 XOR 后的字节)
        ///   之后是 zlib(78 9C + raw deflate + adler32 大端) 逐字节 XOR 0x7E。
        /// </summary>
        public static bool TryEncodeContainer(byte[] payload, out byte[] container, out string why)
        {
            container = null;
            why = null;
            if (payload == null || payload.Length == 0)
            {
                why = "载荷为空";
                return false;
            }

            byte[] deflated;
            try
            {
                using (var outStream = new MemoryStream())
                {
                    using (var ds = new DeflateStream(outStream, CompressionLevel.Optimal, true))
                    {
                        ds.Write(payload, 0, payload.Length);
                    }
                    deflated = outStream.ToArray();
                }
            }
            catch (Exception ex)
            {
                why = "压缩失败：" + ex.Message;
                return false;
            }

            // zlib: 2 字节头 + raw deflate + 4 字节 adler32（大端）
            var zlib = new byte[deflated.Length + 6];
            zlib[0] = 0x78;
            zlib[1] = 0x9C;
            Buffer.BlockCopy(deflated, 0, zlib, 2, deflated.Length);
            uint adler = Adler32(payload);
            zlib[zlib.Length - 4] = (byte)(adler >> 24);
            zlib[zlib.Length - 3] = (byte)(adler >> 16);
            zlib[zlib.Length - 2] = (byte)(adler >> 8);
            zlib[zlib.Length - 1] = (byte)adler;

            var xored = new byte[zlib.Length];
            for (int i = 0; i < zlib.Length; i++) xored[i] = (byte)(zlib[i] ^ XorKey);

            container = new byte[12 + xored.Length];
            container[0] = 0x61;
            container[1] = 0x6B;
            container[2] = 0x7A;
            container[3] = 0x03;
            Buffer.BlockCopy(BitConverter.GetBytes(payload.Length), 0, container, 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(Adler32(xored)), 0, container, 8, 4);
            Buffer.BlockCopy(xored, 0, container, 12, xored.Length);
            why = "akz 容器编码成功：" + container.Length + " 字节";
            return true;
        }

        public static uint Adler32(byte[] data)
        {
            uint a = 1, b = 0;
            for (int i = 0; i < data.Length; i++)
            {
                a = (a + data[i]) % 65521;
                b = (b + a) % 65521;
            }
            return (b << 16) | a;
        }

        private static byte[] Inflate(byte[] data, int skip)
        {
            try
            {
                using (var ms = new MemoryStream(data, skip, data.Length - skip, false))
                using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
                using (var outStream = new MemoryStream())
                {
                    var buffer = new byte[8192];
                    int total = 0;
                    while (total < 64 * 1024 * 1024)
                    {
                        int read = ds.Read(buffer, 0, buffer.Length);
                        if (read <= 0) break;
                        outStream.Write(buffer, 0, read);
                        total += read;
                    }
                    return outStream.Length < 16 ? null : outStream.ToArray();
                }
            }
            catch { return null; }
        }

        /// <summary>
        /// 把 .odcl 变成可渲染的文本。
        /// 1) 内部流本身是 XML / DCL 文本（ODCL 某些版本）→ 直接用；
        /// 2) 内部流是 ODCL 自定义二进制属性流（本文样本都是）→ 抽字符串生成骨架 DCL，
        ///    控件 key 与事件名和老 LSP 完全一致，尺寸/类型需人工微调。
        /// </summary>
        public static bool TryDecodeToText(string path, out string text, out string why)
        {
            text = null;
            why = null;
            byte[] all;
            try { all = File.ReadAllBytes(path); }
            catch (Exception ex) { why = "读取失败：" + ex.Message; return false; }

            byte[] payload;
            if (!TryDecodePayload(all, out payload, out why)) return false;

            // 1) 纯文本 / XML 型内部流
            if (IsMostlyPrintable(payload))
            {
                string asText = FdclProjectLoader.ReadTextFromBytes(payload);
                if (LooksLikeProjectText(asText))
                {
                    text = asText;
                    why += "，内部为文本定义";
                    return true;
                }
            }

            // 2) 二进制属性流 → 骨架 DCL
            string key = FdclProjectLoader.DeriveKey(path);
            string skeleton = BuildSkeletonDcl(payload, key);
            if (string.IsNullOrEmpty(skeleton))
            {
                why += "；内部为 ODCL 自定义属性流，但没抽到任何表单/控件名";
                return false;
            }
            text = skeleton;
            why += "；内部为 ODCL 自定义属性流，已按事件名/控件名生成骨架 DCL（布局与控件类型需微调）";

            try { SaveSkeleton(path, skeleton); } catch { }
            return true;
        }

        private static bool LooksLikeProjectText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string lower = text.ToLowerInvariant();
            return lower.Contains("dialog") || lower.Contains("<form") || lower.Contains(": row")
                   || lower.Contains("edit_box") || lower.Contains("button");
        }

        private static bool IsMostlyPrintable(byte[] data)
        {
            int n = Math.Min(data.Length, 512);
            int ok = 0;
            for (int i = 0; i < n; i++)
            {
                byte b = data[i];
                if (b == 9 || b == 10 || b == 13 || (b >= 32 && b < 127) || b >= 0x80) ok++;
            }
            return ok * 10 > n * 9;
        }

        /// <summary>从 ODCL 属性流里抽 UTF-16 / ASCII 字符串。</summary>
        public static List<string> ExtractStrings(byte[] payload)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            string wide = Encoding.Unicode.GetString(payload);
            string narrow = Encoding.ASCII.GetString(payload);
            foreach (string source in new[] { wide, narrow })
            {
                foreach (Match m in Regex.Matches(source, @"[\x20-\x7E\u4e00-\u9fff]{2,80}"))
                {
                    string s = m.Value.Trim();
                    if (s.Length < 2) continue;
                    if (seen.Add(s)) result.Add(s);
                }
            }
            return result;
        }

        private sealed class ControlRecord
        {
            public string Form;
            public string Name;
            public string Caption;
        }

        /// <summary>
        /// 顺序抽取属性流里的字符串记录：FF FE FF + 长度(1B，0xFF 表示后跟 2B) + UTF-16 字符。
        /// 实测每条简单属性就是「名字 / 事件函数 / 标题 / 字体」这样的相邻记录，
        /// 因此可以从「字体」记录往前回溯出控件名和标题，补上那些没有事件处理函数的控件。
        /// </summary>
        private static List<string> ParseStringRecords(byte[] payload)
        {
            var recs = new List<string>();
            int i = 0;
            while (i + 4 < payload.Length)
            {
                if (payload[i] == 0xFF && payload[i + 1] == 0xFE && payload[i + 2] == 0xFF)
                {
                    int len = payload[i + 3];
                    int p = i + 4;
                    if (len == 0xFF && p + 2 <= payload.Length)
                    {
                        len = payload[p] | (payload[p + 1] << 8);
                        p += 2;
                    }
                    if (len > 0 && len < 4096 && p + len * 2 <= payload.Length)
                    {
                        recs.Add(Encoding.Unicode.GetString(payload, p, len * 2));
                        i = p + len * 2;
                        continue;
                    }
                }
                i++;
            }
            return recs;
        }

        private static bool IsFontName(string s)
        {
            return s.Equals("MS Shell Dlg", StringComparison.OrdinalIgnoreCase)
                   || s.Equals("MS Shell Dlg 2", StringComparison.OrdinalIgnoreCase)
                   || s.Equals("SimSun", StringComparison.OrdinalIgnoreCase)
                   || s.Equals("宋体", StringComparison.OrdinalIgnoreCase)
                   || s.Equals("Tahoma", StringComparison.OrdinalIgnoreCase)
                   || s.Equals("Arial", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTileIdentifier(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length < 2 || s.Length > 64) return false;
            if (s.StartsWith("c:", StringComparison.OrdinalIgnoreCase)) return false;
            if (IsFontName(s)) return false;
            if (s.IndexOf('-') >= 0 && s.Length > 20) return false;      // GUID
            if (s.IndexOf('.') >= 0) return false;
            foreach (char c in s)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')
                          || (c >= '0' && c <= '9') || c == '_';
                if (!ok) return false;
            }
            return !(s[0] >= '0' && s[0] <= '9');
        }

        private static List<ControlRecord> ParseControlRecords(byte[] payload, List<string> forms)
        {
            var result = new List<ControlRecord>();
            List<string> recs = ParseStringRecords(payload);
            string currentForm = forms.Count > 0 ? forms[0] : null;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < recs.Count; i++)
            {
                string rec = recs[i];

                // 事件函数串同时用来跟踪“当前是哪个表单”
                if (rec.StartsWith("c:", StringComparison.OrdinalIgnoreCase))
                {
                    string body = rec.Substring(2);
                    int hash = body.IndexOf('#');
                    if (hash > 0) body = body.Substring(0, hash);
                    string[] parts = body.Split('/');
                    if (parts.Length >= 2) currentForm = parts[0] + "/" + parts[1];
                    continue;
                }

                if (!IsFontName(rec)) continue;

                // 从字体记录往前回溯：跳过事件函数，取标题，再取控件名
                int b = i - 1;
                string caption = null;
                string name = null;
                while (b >= 0 && recs[b].StartsWith("c:", StringComparison.OrdinalIgnoreCase)) b--;
                if (b < 0) continue;
                string cand = recs[b];
                if (IsTileIdentifier(cand))
                {
                    name = cand;
                }
                else
                {
                    caption = cand;
                    b--;
                    while (b >= 0 && recs[b].StartsWith("c:", StringComparison.OrdinalIgnoreCase)) b--;
                    if (b >= 0 && IsTileIdentifier(recs[b])) name = recs[b];
                }

                if (name == null) continue;
                string key = (currentForm ?? "") + "/" + name;
                if (!seen.Add(key)) continue;

                result.Add(new ControlRecord { Form = currentForm, Name = name, Caption = caption });
            }
            return result;
        }

        private static string BuildSkeletonDcl(byte[] payload, string projectKey)
        {
            List<string> strings = ExtractStrings(payload);

            var forms = new List<string>();
            var tiles = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var captions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // 1) 事件函数串 → 表单 + 控件（老 LSP 就是按这些名字调用，最可靠）
            foreach (string raw in strings)
            {
                if (!raw.StartsWith("c:", StringComparison.OrdinalIgnoreCase)) continue;
                string body = raw.Substring(2);
                int hash = body.IndexOf('#');
                if (hash > 0) body = body.Substring(0, hash);
                string[] parts = body.Split('/');
                if (parts.Length < 2) continue;

                string form = parts[0] + "/" + parts[1];
                if (!tiles.ContainsKey(form))
                {
                    tiles[form] = new List<string>();
                    forms.Add(form);
                }
                if (parts.Length >= 3 && parts[2].Length > 0 && !tiles[form].Contains(parts[2]))
                    tiles[form].Add(parts[2]);
            }

            if (forms.Count == 0) return null;

            // 2) 字体记录回溯 → 补上没有事件函数的控件，并带回标题
            foreach (ControlRecord node in ParseControlRecords(payload, forms))
            {
                string form = node.Form ?? forms[0];
                if (!tiles.ContainsKey(form))
                {
                    tiles[form] = new List<string>();
                    forms.Add(form);
                }
                if (!tiles[form].Contains(node.Name)) tiles[form].Add(node.Name);
                if (!string.IsNullOrEmpty(node.Caption))
                    captions[form + "/" + node.Name] = node.Caption;
            }

            var sb = new StringBuilder();
            sb.AppendLine(";; 由 FreePressIde.Fdcl 从二进制 .odcl 自动生成的骨架");
            sb.AppendLine(";; 项目：" + projectKey);
            sb.AppendLine(";; 控件 key 与老 LSP 完全一致；布局与控件类型按名字推断，需要时手工微调");
            sb.AppendLine();

            foreach (string form in forms)
            {
                string[] fp = form.Split('/');
                string dialogName = fp.Length > 1 ? fp[1] : form;
                sb.AppendLine(dialogName + " : dialog { label = \"" + Escape(dialogName) + "\";");
                sb.AppendLine("  : column {");
                foreach (string tile in tiles[form])
                {
                    string caption;
                    captions.TryGetValue(form + "/" + tile, out caption);
                    sb.AppendLine("    " + TileLine(tile, caption));
                }
                if (tiles[form].Count == 0)
                {
                    sb.AppendLine("    : text { key = \"lblHint\"; label = \"" + Escape(dialogName) + "\"; }");
                }
                sb.AppendLine("  }");
                sb.AppendLine("  ok_cancel;");
                sb.AppendLine("}");
                sb.AppendLine();
            }
            return sb.ToString();
        }

        private static string Escape(string s)
        {
            return (s ?? string.Empty).Replace("\"", "'").Replace("\r", " ").Replace("\n", " ");
        }

        private static string TileLine(string tile, string caption)
        {
            string label = string.IsNullOrEmpty(caption) ? tile : caption;
            string lower = tile.ToLowerInvariant();
            string type = "edit_box";
            if (lower.Contains("button") || lower.StartsWith("btn")) type = "button";
            else if (lower.Contains("combo")) type = "popup_list";
            else if (lower.Contains("list") || lower.Contains("grid")) type = "list_box";
            else if (lower.Contains("check") || lower.Contains("toggle")) type = "toggle";
            else if (lower.Contains("radio") || lower.Contains("option")) type = "radio_button";
            else if (lower.StartsWith("label") || lower.Contains("text") || lower.Contains("hbox")) type = "text";
            else if (lower.Contains("picture") || lower.Contains("image") || lower.Contains("icon")) type = "text";

            if (type == "button")
                return ": button { key = \"" + tile + "\"; label = \"" + Escape(label) + "\"; }";
            if (type == "toggle" || type == "radio_button")
                return ": " + type + " { key = \"" + tile + "\"; label = \"" + Escape(label) + "\"; }";
            if (type == "text")
                return ": text { key = \"" + tile + "\"; label = \"" + Escape(label) + "\"; }";
            if (type == "popup_list" || type == "list_box")
                return ": " + type + " { key = \"" + tile + "\"; label = \"" + Escape(label) + "\"; height = 3; }";
            return ": edit_box { key = \"" + tile + "\"; label = \"" + Escape(label) + "\"; edit_width = 20; }";
        }

        private static void SaveSkeleton(string odclPath, string skeleton)
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FreePress", "odcl");
            Directory.CreateDirectory(dir);
            string name = Path.GetFileNameWithoutExtension(odclPath) + ".dcl";
            File.WriteAllText(Path.Combine(dir, name), skeleton, new UTF8Encoding(true));
        }
    }
}
