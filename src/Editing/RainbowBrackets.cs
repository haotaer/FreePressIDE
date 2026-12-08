using System;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace FreePressIde.Editing
{
    /// <summary>
    /// 彩虹括号着色器（VS Code Bracket Pair Colorization 的等价实现）。
    /// 按括号嵌套深度交替上色，让 AutoLISP 那种"一屏几十层括号"的代码也能一眼看出层次。
    /// 做法：DocumentColorizingTransformer 改每个括号字符的前景色，深度表在文本变化后防抖重算。
    /// </summary>
    public sealed class RainbowBracketColorizer : DocumentColorizingTransformer
    {
        private readonly TextEditor _editor;
        private readonly DispatcherTimer _timer;
        private int[] _lineDepths = Array.Empty<int>();

        // 深色 / 浅色主题下都能看清的高饱和色（与 VS Code rainbow 色板一致）
        private static readonly Brush[] Brushes = CreateBrushes();

        private static Brush[] CreateBrushes()
        {
            Color[] colors =
            {
                Color.FromRgb(0xFF, 0xD7, 0x00), // 金
                Color.FromRgb(0xDA, 0x70, 0xD6), // 紫
                Color.FromRgb(0x17, 0x9F, 0xFF), // 蓝
                Color.FromRgb(0x3F, 0xB9, 0x50), // 绿
                Color.FromRgb(0xFF, 0x8C, 0x00), // 橙
                Color.FromRgb(0xE7, 0x48, 0x56), // 红
            };
            var list = new Brush[colors.Length];
            for (int i = 0; i < colors.Length; i++)
            {
                var b = new SolidColorBrush(colors[i]);
                b.Freeze();
                list[i] = b;
            }
            return list;
        }

        public RainbowBracketColorizer(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _timer.Tick += (s, e) =>
            {
                _timer.Stop();
                Recompute();
                _editor.TextArea.TextView.Redraw();
            };
            _editor.Document.TextChanged += (s, e) =>
            {
                _timer.Stop();
                _timer.Start();
            };
            Recompute();
        }

        /// <summary>重新扫描全文，记录每一行行首的括号深度。</summary>
        private void Recompute()
        {
            TextDocument doc = _editor.Document;
            if (doc == null)
            {
                _lineDepths = Array.Empty<int>();
                return;
            }
            int lineCount = doc.LineCount;
            var depths = new int[lineCount];
            int depth = 0;
            bool inString = false;
            bool inLineComment = false;
            int line = 0;
            for (int i = 0; i < doc.TextLength; i++)
            {
                char c = doc.GetCharAt(i);
                if (c == '\n')
                {
                    line++;
                    inLineComment = false;
                    if (line < lineCount) depths[line] = depth;
                    continue;
                }
                if (inLineComment) continue;
                if (c == ';' && !inString) { inLineComment = true; continue; }
                if (c == '"') { inString = !inString; continue; }
                if (inString) continue;
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}')
                {
                    if (depth > 0) depth--;
                }
            }
            _lineDepths = depths;
        }

        protected override void ColorizeLine(DocumentLine line)
        {
            if (_lineDepths.Length == 0 || line.LineNumber > _lineDepths.Length) return;
            int depth = _lineDepths[line.LineNumber - 1];
            string text = _editor.Document.GetText(line);
            bool inString = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == ';') break;              // 行注释后面不再着色
                if (c == '"') { inString = !inString; continue; }
                if (inString) continue;
                bool open = c == '(' || c == '[' || c == '{';
                bool close = c == ')' || c == ']' || c == '}';
                if (!open && !close) continue;
                Brush brush = Brushes[(close && depth > 0 ? depth - 1 : depth) % Brushes.Length];
                int offset = line.Offset + i;
                ChangeLinePart(offset, offset + 1, element =>
                    element.TextRunProperties.SetForegroundBrush(brush));
                if (open) depth++;
                else if (depth > 0) depth--;
            }
        }
    }

    /// <summary>编辑器侧开关（设置里能一键关掉，毕竟有人不喜欢花括号上色）。</summary>
    public static class RainbowBracketSettings
    {
        public static bool Enabled = true;
    }
}
