using System;
using System.IO;
using System.Text;
using FreePress.LispDebugger.Core;

namespace FreePress.LispDebugger.AutoCAD
{
    /// <summary>
    /// LISPSYS 感知的 LSP 编码适配。
    ///
    /// AutoCAD 2021+ 引入 LISPSYS：
    ///   LISPSYS = 1  → AutoLISP 源码按 Unicode(UTF-8) 解释；
    ///   LISPSYS = 0（或旧版本根本没有该变量）→ 按 ANSI（简体中文为 GBK/936）解释。
    ///
    /// 编辑器内部统一用 Unicode 文本，因此在把文件交给 CAD 的 load 之前，
    /// 如果文件编码与当前 LISPSYS 要求不一致，就生成一份目标编码的临时副本再加载。
    /// </summary>
    public static class LispEncodingAdapter
    {
        private const int AnsiCodePage = 936;
        private const int Utf8CodePage = 65001;

        /// <summary>读取 LISPSYS；变量不存在或读取失败返回 -1。</summary>
        public static int GetLispSys()
        {
            try
            {
                object value = Autodesk.AutoCAD.ApplicationServices.Application.GetSystemVariable("LISPSYS");
                if (value == null)
                {
                    return -1;
                }

                int result;
                if (int.TryParse(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture), out result))
                {
                    return result;
                }
            }
            catch (Exception)
            {
                // 旧版 CAD 没有该变量。
            }
            return -1;
        }

        /// <summary>当前 CAD 是否要求 ANSI(GBK) 编码的 LSP。</summary>
        public static bool RequiresAnsi
        {
            get { return GetLispSys() < 1; }
        }

        /// <summary>
        /// 桥脚本（由本程序生成、交给 CAD 命令行执行）必须按当前 LISPSYS 能识别的编码写盘：
        /// LISPSYS>=1 用带 BOM 的 UTF-8，否则用 ANSI(GBK)。否则脚本里的中文会变成乱码。
        /// </summary>
        public static Encoding GetScriptEncoding()
        {
            if (GetLispSys() >= 1)
            {
                return new UTF8Encoding(true);
            }

            try
            {
                return Encoding.GetEncoding(AnsiCodePage);
            }
            catch (Exception)
            {
                return new UTF8Encoding(false);
            }
        }

        /// <summary>
        /// 返回可以交给 (load ...) 的文件路径。需要转码时返回临时文件路径，
        /// 并置 temporary = true（调用方负责删除）。
        /// </summary>
        public static string PrepareForLoad(string path, TextFileContent content, out bool temporary, out string note)
        {
            temporary = false;
            note = string.Empty;

            if (string.IsNullOrEmpty(path) || content == null || string.IsNullOrEmpty(content.Text))
            {
                return path;
            }

            string extension = Path.GetExtension(path) ?? string.Empty;
            if (extension.Equals(".fas", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".vlx", StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }

            int lispsys = GetLispSys();
            bool wantUtf8 = lispsys >= 1;
            bool sourceUtf8 = content.Encoding != null && content.Encoding.CodePage == Utf8CodePage;

            if (IsAsciiOnly(content.Text))
            {
                return path;
            }

            if (wantUtf8 && sourceUtf8)
            {
                return path;
            }

            if (!wantUtf8 && !sourceUtf8 && content.Encoding != null && content.Encoding.CodePage == AnsiCodePage)
            {
                return path;
            }

            try
            {
                Encoding target = wantUtf8
                    ? new UTF8Encoding(true)
                    : Encoding.GetEncoding(AnsiCodePage);

                string tempPath = Path.Combine(Path.GetTempPath(),
                    "FreeLisp_" + Guid.NewGuid().ToString("N") + extension);

                string body = content.Text;
                byte[] bom = wantUtf8 ? target.GetPreamble() : new byte[0];
                byte[] bytes = target.GetBytes(body);

                using (FileStream stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.Read))
                {
                    if (bom.Length > 0)
                    {
                        stream.Write(bom, 0, bom.Length);
                    }
                    stream.Write(bytes, 0, bytes.Length);
                }

                temporary = true;
                note = wantUtf8
                    ? "LISPSYS=" + lispsys.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                      "，已把源码转成 UTF-8 临时副本后加载。"
                    : "当前 CAD 不支持 LISPSYS 或 LISPSYS=0，已把源码转成 ANSI(GBK) 临时副本后加载。";
                return tempPath;
            }
            catch (Exception ex)
            {
                note = "编码转换失败，按原文件加载：" + ex.Message;
                return path;
            }
        }

        private static bool IsAsciiOnly(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] > 127)
                {
                    return false;
                }
            }
            return true;
        }
    }
}
