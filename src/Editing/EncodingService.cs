using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: VS Code files.encoding + JetBrains File Encodings
    //  参考: src/vs/workbench/contrib/files/
    //
    //  文件编码检测与转换：自动检测 BOM/UTF-8/GBK/GB2312 等，
    //  支持重新以指定编码打开、转换编码保存。
    // ════════════════════════════════════════════════════════════════

    /// <summary>支持的文件编码。</summary>
    public enum FileEncoding
    {
        Utf8,
        Utf8WithBom,
        Utf16LE,
        Utf16BE,
        Gbk,
        Gb2312,
        Big5,
        Ascii,
        Latin1,
        ShiftJis,
        Unknown
    }

    /// <summary>编码信息。</summary>
    public sealed class EncodingInfo
    {
        public FileEncoding Encoding { get; set; }
        public string DisplayName { get; set; }
        public bool HasBom { get; set; }
        public int Confidence { get; set; } // 0-100
        public System.Text.Encoding TextEncoding { get; set; }

        public string DisplayLabel => $"{DisplayName}" + (HasBom ? " (BOM)" : "") + (Confidence < 100 ? $" [{Confidence}%]" : "");
    }

    /// <summary>
    /// 文件编码检测器。
    /// 对应 VS Code 的 encoding detection + JetBrains 的 file encoding guesser。
    /// </summary>
    public static class EncodingDetector
    {
        /// <summary>检测文件字节的编码。</summary>
        public static EncodingInfo Detect(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
                return new EncodingInfo { Encoding = FileEncoding.Unknown, DisplayName = "未知", Confidence = 0 };

            var info = new EncodingInfo();

            // 1. BOM 检测
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                info.Encoding = FileEncoding.Utf8WithBom;
                info.HasBom = true;
                info.DisplayName = "UTF-8";
                info.Confidence = 100;
                info.TextEncoding = new UTF8Encoding(true);
                return info;
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                info.Encoding = FileEncoding.Utf16LE;
                info.HasBom = true;
                info.DisplayName = "UTF-16 LE";
                info.Confidence = 100;
                info.TextEncoding = Encoding.Unicode;
                return info;
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                info.Encoding = FileEncoding.Utf16BE;
                info.HasBom = true;
                info.DisplayName = "UTF-16 BE";
                info.Confidence = 100;
                info.TextEncoding = Encoding.BigEndianUnicode;
                return info;
            }

            // 2. 尝试 UTF-8 无 BOM（严格校验）
            if (IsValidUtf8(bytes))
            {
                info.Encoding = FileEncoding.Utf8;
                info.DisplayName = "UTF-8";
                info.Confidence = 95;
                info.TextEncoding = new UTF8Encoding(false);
                return info;
            }

            // 3. 纯 ASCII
            if (bytes.All(b => b < 0x80))
            {
                info.Encoding = FileEncoding.Ascii;
                info.DisplayName = "ASCII";
                info.Confidence = 90;
                info.TextEncoding = Encoding.ASCII;
                return info;
            }

            // 4. 尝试 GBK/GB2312
            if (TryDecode(bytes, Encoding.GetEncoding("GBK"), out var gbkScore))
            {
                info.Encoding = FileEncoding.Gbk;
                info.DisplayName = "GBK";
                info.Confidence = gbkScore;
                info.TextEncoding = Encoding.GetEncoding("GBK");
                return info;
            }

            // 5. 尝试 Big5
            if (TryDecode(bytes, Encoding.GetEncoding("Big5"), out var big5Score))
            {
                info.Encoding = FileEncoding.Big5;
                info.DisplayName = "Big5";
                info.Confidence = big5Score;
                info.TextEncoding = Encoding.GetEncoding("Big5");
                return info;
            }

            // 6. 尝试 Shift-JIS
            if (TryDecode(bytes, Encoding.GetEncoding("shift_jis"), out var sjisScore))
            {
                info.Encoding = FileEncoding.ShiftJis;
                info.DisplayName = "Shift-JIS";
                info.Confidence = sjisScore;
                info.TextEncoding = Encoding.GetEncoding("shift_jis");
                return info;
            }

            // 7. 回退到 Latin1
            info.Encoding = FileEncoding.Latin1;
            info.DisplayName = "Latin1 (ISO-8859-1)";
            info.Confidence = 50;
            info.TextEncoding = Encoding.GetEncoding("ISO-8859-1");
            return info;
        }

        /// <summary>检测文件的编码。</summary>
        public static EncodingInfo DetectFile(string filePath)
        {
            try
            {
                var bytes = File.ReadAllBytes(filePath);
                return Detect(bytes);
            }
            catch
            {
                return new EncodingInfo { Encoding = FileEncoding.Unknown, DisplayName = "检测失败", Confidence = 0 };
            }
        }

        /// <summary>以指定编码读取文件。</summary>
        public static string ReadFile(string filePath, System.Text.Encoding encoding)
        {
            return File.ReadAllText(filePath, encoding);
        }

        /// <summary>以指定编码自动检测并读取文件。</summary>
        public static (string text, EncodingInfo info) ReadFileAuto(string filePath)
        {
            var info = DetectFile(filePath);
            var text = ReadFile(filePath, info.TextEncoding ?? Encoding.UTF8);
            return (text, info);
        }

        /// <summary>以指定编码保存文件。</summary>
        public static void WriteFile(string filePath, string content, FileEncoding encoding)
        {
            System.Text.Encoding enc = encoding switch
            {
                FileEncoding.Utf8 => new UTF8Encoding(false),
                FileEncoding.Utf8WithBom => new UTF8Encoding(true),
                FileEncoding.Utf16LE => Encoding.Unicode,
                FileEncoding.Utf16BE => Encoding.BigEndianUnicode,
                FileEncoding.Gbk => Encoding.GetEncoding("GBK"),
                FileEncoding.Gb2312 => Encoding.GetEncoding("GB2312"),
                FileEncoding.Big5 => Encoding.GetEncoding("Big5"),
                FileEncoding.Ascii => Encoding.ASCII,
                FileEncoding.Latin1 => Encoding.GetEncoding("ISO-8859-1"),
                FileEncoding.ShiftJis => Encoding.GetEncoding("shift_jis"),
                _ => new UTF8Encoding(false)
            };
            File.WriteAllText(filePath, content, enc);
        }

        /// <summary>UTF-8 严格校验。</summary>
        private static bool IsValidUtf8(byte[] bytes)
        {
            int i = 0;
            while (i < bytes.Length)
            {
                byte b = bytes[i];
                if (b < 0x80) { i++; continue; }

                int charLen;
                byte minVal;
                if ((b & 0xE0) == 0xC0) { charLen = 2; minVal = 0xC2; }
                else if ((b & 0xF0) == 0xE0) { charLen = 3; minVal = 0xE0; }
                else if ((b & 0xF8) == 0xF0) { charLen = 4; minVal = 0xF0; }
                else return false;

                if (b < minVal) return false; // 过长编码

                if (i + charLen > bytes.Length) return false;

                for (int j = 1; j < charLen; j++)
                {
                    if ((bytes[i + j] & 0xC0) != 0x80) return false;
                }

                i += charLen;
            }
            return true;
        }

        /// <summary>尝试用指定编码解码，返回置信度。</summary>
        private static bool TryDecode(byte[] bytes, System.Text.Encoding enc, out int score)
        {
            try
            {
                // 使用 DecoderFallback 统计替换字符
                var decoder = enc.GetDecoder();
                var fallback = new CountingDecoderFallback();
                var decoderWithFallback = new System.Text.DecoderReplacementFallback("\uFFFD");
                // 直接解码
                var result = enc.GetString(bytes);
                // 检查是否含替换字符
                int replacementCount = result.Count(c => c == '\uFFFD');
                if (replacementCount == 0)
                {
                    score = 85;
                    return true;
                }
                // 少量替换也能接受
                double ratio = (double)replacementCount / result.Length;
                if (ratio < 0.01)
                {
                    score = 70;
                    return true;
                }
                score = 0;
                return false;
            }
            catch
            {
                score = 0;
                return false;
            }
        }

        private sealed class CountingDecoderFallback : System.Text.DecoderFallback
        {
            public int Count { get; private set; }
            public override int MaxCharCount => 1;
            public override System.Text.DecoderFallbackBuffer CreateFallbackBuffer()
            {
                return new CountingFallbackBuffer(this);
            }
            private sealed class CountingFallbackBuffer : System.Text.DecoderFallbackBuffer
            {
                private readonly CountingDecoderFallback _outer;
                public CountingFallbackBuffer(CountingDecoderFallback outer) { _outer = outer; }
                public override bool Fallback(byte[] bytesUnknown, int index)
                {
                    _outer.Count++;
                    return false;
                }
                public override char GetNextChar() => '\uFFFD';
                public override bool MovePrevious() => false;
                public override int Remaining => 0;
            }
        }
    }

    /// <summary>
    /// 编码选择对话框。
    /// 对应 VS Code 的 "Reopen with Encoding" / "Save with Encoding"。
    /// </summary>
    public sealed class EncodingSelectionDialog : Window
    {
        public FileEncoding? SelectedEncoding { get; private set; }
        private readonly ComboBox _combo;

        public EncodingSelectionDialog(string title, FileEncoding? current = null)
        {
            Title = title;
            Width = 360;
            Height = 160;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var panel = new StackPanel { Margin = new Thickness(12) };

            panel.Children.Add(new TextBlock
            {
                Text = "选择编码：",
                Margin = new Thickness(0, 0, 0, 6)
            });

            _combo = new ComboBox { Margin = new Thickness(0, 0, 0, 12) };
            var encodings = new List<KeyValuePair<FileEncoding, string>>
            {
                new(FileEncoding.Utf8, "UTF-8（无 BOM）"),
                new(FileEncoding.Utf8WithBom, "UTF-8（带 BOM）"),
                new(FileEncoding.Utf16LE, "UTF-16 LE"),
                new(FileEncoding.Utf16BE, "UTF-16 BE"),
                new(FileEncoding.Gbk, "GBK"),
                new(FileEncoding.Gb2312, "GB2312"),
                new(FileEncoding.Big5, "Big5"),
                new(FileEncoding.ShiftJis, "Shift-JIS"),
                new(FileEncoding.Ascii, "ASCII"),
                new(FileEncoding.Latin1, "Latin1 (ISO-8859-1)"),
            };
            _combo.ItemsSource = encodings;
            _combo.DisplayMemberPath = "Value";
            _combo.SelectedValuePath = "Key";
            if (current.HasValue)
                _combo.SelectedValue = current.Value;
            else
                _combo.SelectedIndex = 0;
            panel.Children.Add(_combo);

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var btnOk = new Button { Content = "确定", Padding = new Thickness(16, 3, 16, 3), Margin = new Thickness(0, 0, 8, 0) };
            var btnCancel = new Button { Content = "取消", Padding = new Thickness(16, 3, 16, 3) };
            btnOk.Click += (s, e) => { SelectedEncoding = (FileEncoding)_combo.SelectedValue; DialogResult = true; Close(); };
            btnCancel.Click += (s, e) => { DialogResult = false; Close(); };
            btnPanel.Children.Add(btnOk);
            btnPanel.Children.Add(btnCancel);
            panel.Children.Add(btnPanel);

            Content = panel;
        }
    }
}
