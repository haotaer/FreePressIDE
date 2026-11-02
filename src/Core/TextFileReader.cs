using System;
using System.IO;
using System.Text;

namespace FreePress.LispDebugger.Core
{
    public sealed class TextFileContent
    {
        public string Text { get; set; }
        public Encoding Encoding { get; set; }
        public bool HasBom { get; set; }
        public string EncodingName { get; set; }

        public TextFileContent()
        {
            Text = string.Empty;
            Encoding = Encoding.UTF8;
            EncodingName = "UTF-8";
        }
    }

    /// <summary>
    /// 读取 AutoLISP 源码。优先按 BOM；没有 BOM 时先尝试验证 UTF-8，
    /// 失败则按简体中文 Windows 常用的 GBK(936) 解码。
    /// </summary>
    public static class TextFileReader
    {
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static TextFileContent Read(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("文件路径不能为空。", "path");
            }

            return Decode(File.ReadAllBytes(path));
        }

        public static TextFileContent Decode(byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException("bytes");
            }

            Encoding encoding;
            int offset = 0;
            bool hasBom = false;
            string name;

            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                encoding = new UTF8Encoding(false, false);
                offset = 3;
                hasBom = true;
                name = "UTF-8 (BOM)";
            }
            else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                encoding = new UnicodeEncoding(false, false, false);
                offset = 2;
                hasBom = true;
                name = "UTF-16 LE (BOM)";
            }
            else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                encoding = new UnicodeEncoding(true, false, false);
                offset = 2;
                hasBom = true;
                name = "UTF-16 BE (BOM)";
            }
            else if (IsValidUtf8(bytes))
            {
                encoding = new UTF8Encoding(false, false);
                name = "UTF-8";
            }
            else
            {
                encoding = GetGbkOrLatin1();
                name = encoding.CodePage == 936 ? "GBK (936)" : "Latin-1";
            }

            string text = encoding.GetString(bytes, offset, bytes.Length - offset);
            if (text.Length > 0 && text[0] == '\uFEFF')
            {
                text = text.Substring(1);
            }

            text = NormalizeNewLines(text);

            return new TextFileContent
            {
                Text = text,
                Encoding = encoding,
                HasBom = hasBom,
                EncodingName = name
            };
        }

        public static int CountLines(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }

            int count = 1;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    count++;
                }
            }
            return count;
        }

        public static string NormalizeNewLines(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            if (text.IndexOf('\r') < 0)
            {
                return text;
            }

            StringBuilder sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                    }
                    sb.Append('\n');
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static bool IsValidUtf8(byte[] bytes)
        {
            if (bytes.Length == 0)
            {
                return true;
            }

            try
            {
                StrictUtf8.GetString(bytes);
                return true;
            }
            catch (DecoderFallbackException)
            {
                return false;
            }
        }

        private static Encoding GetGbkOrLatin1()
        {
            try
            {
                return Encoding.GetEncoding(936);
            }
            catch (Exception)
            {
                try
                {
                    return Encoding.GetEncoding(28591); // ISO-8859-1
                }
                catch (Exception)
                {
                    return Encoding.UTF8;
                }
            }
        }
    }
}
