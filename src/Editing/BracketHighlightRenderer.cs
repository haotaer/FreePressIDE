using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace FreePressIde.Editing
{
    /// <summary>
    /// 括号配对着色：光标落在左/右括号上时，把它和它的配对括号一起刷色。
    ///
    /// 为什么单独写一个渲染层而不是复用 TextMarkerService：
    /// 标记服务是按"整行/整段"着色（断点、当前行、波浪线），括号只需要 1 个字符，
    /// 而且必须精确贴着字形边缘。用 <see cref="BackgroundGeometryBuilder"/> 拿到
    /// 该字符的矩形再画圆角块，视觉上和 VS Code 的 bracketMatch 一致。
    ///
    /// 层用 <c>KnownLayer.Selection</c>：它在文字下面、背景上面，正好就是"高亮底色"的位置。
    /// </summary>
    public sealed class BracketHighlightRenderer : IBackgroundRenderer
    {
        private readonly TextView _textView;
        private Brush _fill;
        private Pen _pen;
        private Brush _fillError;
        private Pen _penError;

        /// <summary>左括号偏移，-1 表示没有。</summary>
        public int OpenOffset = -1;

        /// <summary>右括号偏移，-1 表示没有。</summary>
        public int CloseOffset = -1;

        /// <summary>匹配失败（有左无右 / 有右无左）。用错误色画，和 VS Code 一样。</summary>
        public bool Mismatch;

        public BracketHighlightRenderer(TextView textView)
        {
            _textView = textView;
            UpdatePen();
        }

        public KnownLayer Layer
        {
            get { return KnownLayer.Selection; }
        }

        /// <summary>换主题时调用；颜色由 IdeTheme 的强调色/错误色推导，保持和整体配色一致。</summary>
        public void SetColors(Color accent, Color error)
        {
            // 0x66 是实测值：深色下看得清、浅色下不发脏，也不至于盖住字形。
            // 之前用 0x46 太淡，用户会以为"高亮没生效"。
            _fill = new SolidColorBrush(Color.FromArgb(0x66, accent.R, accent.G, accent.B));
            _fill.Freeze();
            _pen = new Pen(new SolidColorBrush(Color.FromArgb(0xE0, accent.R, accent.G, accent.B)), 1.5);
            _pen.Freeze();

            _fillError = new SolidColorBrush(Color.FromArgb(0x80, error.R, error.G, error.B));
            _fillError.Freeze();
            _penError = new Pen(new SolidColorBrush(error), 1.5);
            _penError.Freeze();

            Redraw();
        }

        /// <summary>标记两个位置并请求重绘。</summary>
        public void SetMatch(int openOffset, int closeOffset, bool mismatch)
        {
            if (OpenOffset == openOffset && CloseOffset == closeOffset && Mismatch == mismatch)
            {
                return;
            }
            OpenOffset = openOffset;
            CloseOffset = closeOffset;
            Mismatch = mismatch;
            Redraw();
        }

        public void Clear()
        {
            SetMatch(-1, -1, false);
        }

        public void Redraw()
        {
            if (_textView != null)
            {
                _textView.InvalidateLayer(Layer);
            }
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (textView == null || drawingContext == null || !textView.VisualLinesValid)
            {
                return;
            }
            TextDocument document = textView.Document;
            if (document == null)
            {
                return;
            }
            DrawOne(textView, drawingContext, document, OpenOffset);
            DrawOne(textView, drawingContext, document, CloseOffset);
        }

        private void DrawOne(TextView textView, DrawingContext drawingContext, TextDocument document, int offset)
        {
            if (offset < 0 || offset >= document.TextLength)
            {
                return;
            }
            var segment = new TextSegment { StartOffset = offset, Length = 1 };
            Brush fill = Mismatch ? _fillError : _fill;
            Pen pen = Mismatch ? _penError : _pen;
            try
            {
                foreach (Rect rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                {
                    Rect inflate = rect;
                    inflate.Inflate(0.5, 0.5);
                    drawingContext.DrawRoundedRectangle(fill, pen, inflate, 2, 2);
                }
            }
            catch
            {
                // 视觉行还没生成时（极端滚动位置）会抛，忽略即可，下一次重绘会补上
            }
        }

        private void UpdatePen()
        {
            if (_pen == null)
            {
                _pen = new Pen(_fill, 1);
                _pen.Freeze();
            }
        }
    }

    /// <summary>
    /// 括号匹配算法。<see cref="BuildMask"/> 先把"字符串/注释里的字符"标出来，
    /// 匹配时跳过它们 —— 否则 LISP 里 <c>"; (foo"</c> 这种注释会算出错误配对。
    /// </summary>
    public static class BracketMatcher
    {
        public const string Openers = "([{";
        public const string Closers = ")]}";

        public static bool IsBracket(char c)
        {
            return Openers.IndexOf(c) >= 0 || Closers.IndexOf(c) >= 0;
        }

        public static bool IsOpener(char c)
        {
            return Openers.IndexOf(c) >= 0;
        }

        public static bool IsCloser(char c)
        {
            return Closers.IndexOf(c) >= 0;
        }

        /// <summary>c1 和 c2 是不是一对合法括号。</summary>
        public static bool IsPair(char open, char close)
        {
            return (open == '(' && close == ')')
                || (open == '[' && close == ']')
                || (open == '{' && close == '}');
        }

        /// <summary>
        /// 计算"代码区"掩码：mask[i] == true 表示第 i 个字符在代码里（不在字符串/注释里）。
        /// 语言只分两类：Lisp（; 行注释）与类 C（// 、/* */ 、" " 、' '）。
        /// </summary>
        public static bool[] BuildMask(string text, bool lisp)
        {
            if (text == null)
            {
                return new bool[0];
            }
            var mask = new bool[text.Length];
            if (lisp)
            {
                bool inString = false;
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    if (inString)
                    {
                        if (c == '\\' && i + 1 < text.Length)
                        {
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
                    mask[i] = true;
                }
                return mask;
            }

            bool str = false;
            bool chr = false;
            bool lineComment = false;
            bool blockComment = false;
            bool verbatim = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                char next = i + 1 < text.Length ? text[i + 1] : '\0';
                if (lineComment)
                {
                    if (c == '\n') { lineComment = false; mask[i] = true; }
                    continue;
                }
                if (blockComment)
                {
                    if (c == '*' && next == '/') { blockComment = false; i++; }
                    continue;
                }
                if (str)
                {
                    if (verbatim)
                    {
                        if (c == '"' && next == '"') { i++; continue; }
                        if (c == '"') { str = false; verbatim = false; }
                        continue;
                    }
                    if (c == '\\' && i + 1 < text.Length) { i++; continue; }
                    if (c == '"') { str = false; }
                    continue;
                }
                if (chr)
                {
                    if (c == '\\' && i + 1 < text.Length) { i++; continue; }
                    if (c == '\'') { chr = false; }
                    continue;
                }
                if (c == '/' && next == '/') { lineComment = true; i++; continue; }
                if (c == '/' && next == '*') { blockComment = true; i++; continue; }
                if (c == '@' && next == '"') { str = true; verbatim = true; mask[i] = true; continue; }
                if (c == '"') { str = true; continue; }
                if (c == '\'') { chr = true; continue; }
                mask[i] = true;
            }
            return mask;
        }

        /// <summary>
        /// 在 caret 附近找括号并配对。
        /// 返回值：找到时为 true，open/close 为两个偏移（单个括号未配对时另一个为 -1），mismatch 表示失败。
        /// </summary>
        public static bool TryMatch(string text, bool[] mask, int caretOffset,
            out int open, out int close, out bool mismatch)
        {
            open = -1;
            close = -1;
            mismatch = false;
            if (string.IsNullOrEmpty(text) || mask == null || mask.Length != text.Length)
            {
                return false;
            }

            // 光标优先看左边那个字符（刚输入完括号时 caret 在括号右侧），再看右边
            int pos = -1;
            if (caretOffset - 1 >= 0 && caretOffset - 1 < text.Length
                && mask[caretOffset - 1] && IsBracket(text[caretOffset - 1]))
            {
                pos = caretOffset - 1;
            }
            else if (caretOffset >= 0 && caretOffset < text.Length
                && mask[caretOffset] && IsBracket(text[caretOffset]))
            {
                pos = caretOffset;
            }
            if (pos < 0)
            {
                return false;
            }

            char c = text[pos];
            bool forward = Openers.IndexOf(c) >= 0;
            int other = forward ? ScanForward(text, mask, pos, c) : ScanBackward(text, mask, pos, c);
            if (forward)
            {
                open = pos;
                close = other;
            }
            else
            {
                open = other;
                close = pos;
            }
            mismatch = other < 0;
            return true;
        }

        private static int ScanForward(string text, bool[] mask, int from, char opener)
        {
            return FindClose(text, mask, from);
        }

        private static int ScanBackward(string text, bool[] mask, int from, char closer)
        {
            return FindOpen(text, mask, from);
        }

        /// <summary>
        /// 从 openerIndex 向后找与它配对的 closer（混合括号感知：<c>( [ ) ]</c> 里的 <c>)</c>
        /// 不会被当成 <c>(</c> 的配对，而是跳过）。找不到返回 -1。
        /// </summary>
        public static int FindClose(string text, bool[] mask, int openerIndex)
        {
            if (string.IsNullOrEmpty(text) || mask == null || mask.Length != text.Length)
            {
                return -1;
            }
            if (openerIndex < 0 || openerIndex >= text.Length || !IsOpener(text[openerIndex]))
            {
                return -1;
            }
            var stack = new Stack<int>();
            stack.Push(openerIndex);
            for (int i = openerIndex + 1; i < text.Length; i++)
            {
                if (!mask[i])
                {
                    continue;
                }
                char c = text[i];
                if (IsOpener(c))
                {
                    stack.Push(i);
                }
                else if (IsCloser(c) && stack.Count > 0 && IsPair(text[stack.Peek()], c))
                {
                    stack.Pop();
                    if (stack.Count == 0)
                    {
                        return i;
                    }
                }
            }
            return -1;
        }

        /// <summary>从 closerIndex 向前找与它配对的 opener；找不到返回 -1。</summary>
        public static int FindOpen(string text, bool[] mask, int closerIndex)
        {
            if (string.IsNullOrEmpty(text) || mask == null || mask.Length != text.Length)
            {
                return -1;
            }
            if (closerIndex < 0 || closerIndex >= text.Length || !IsCloser(text[closerIndex]))
            {
                return -1;
            }
            var stack = new Stack<int>();
            stack.Push(closerIndex);
            for (int i = closerIndex - 1; i >= 0; i--)
            {
                if (!mask[i])
                {
                    continue;
                }
                char c = text[i];
                if (IsCloser(c))
                {
                    stack.Push(i);
                }
                else if (IsOpener(c) && stack.Count > 0 && IsPair(c, text[stack.Peek()]))
                {
                    stack.Pop();
                    if (stack.Count == 0)
                    {
                        return i;
                    }
                }
            }
            return -1;
        }

        /// <summary>
        /// 找"包住 offset 的最内层括号对"。
        ///
        /// 这才是编辑器里最常见的使用场景：光标停在 <c>(foo |bar)</c> 中间，
        /// 用户想看到的是这一整对括号，而不是"光标旁边正好有括号"。
        /// 之前的实现只在光标贴住括号字符时才高亮，所以看起来像"括号高亮没生效"。
        ///
        /// offset 落在右括号上时按"该右括号属于外层"处理（光标在 <c>(a)|</c> 仍高亮外层）。
        /// </summary>
        public static bool FindEnclosing(string text, bool[] mask, int offset,
            out int open, out int close, out bool mismatch)
        {
            open = -1;
            close = -1;
            mismatch = false;
            if (string.IsNullOrEmpty(text) || mask == null || mask.Length != text.Length)
            {
                return false;
            }
            if (offset < 0)
            {
                offset = 0;
            }
            if (offset > text.Length)
            {
                offset = text.Length;
            }

            // 从左到光标扫一遍，栈顶就是"当前还开着的、最内层的左括号"
            var stack = new Stack<int>();
            int limit = Math.Min(offset, text.Length);
            for (int i = 0; i < limit; i++)
            {
                if (!mask[i])
                {
                    continue;
                }
                char c = text[i];
                if (IsOpener(c))
                {
                    stack.Push(i);
                }
                else if (IsCloser(c) && stack.Count > 0)
                {
                    if (IsPair(text[stack.Peek()], c))
                    {
                        stack.Pop();
                    }
                    else
                    {
                        // 括号错配：保留现场，交给下面标成 mismatch
                        mismatch = true;
                    }
                }
            }

            if (stack.Count == 0)
            {
                return false;
            }
            open = stack.Peek();
            close = FindClose(text, mask, open);
            if (close < 0)
            {
                mismatch = true;
            }
            return true;
        }

        /// <summary>
        /// 光标右侧第一个左括号（及它的配对）。
        /// 用于"光标在一行末尾 / 空行 / 注释后"这种左边没有未闭合括号的位置，
        /// 让用户至少能看到下一个结构的边界，而不是什么都不显示。
        /// </summary>
        public static bool FindAhead(string text, bool[] mask, int offset,
            out int open, out int close, out bool mismatch)
        {
            open = -1;
            close = -1;
            mismatch = false;
            if (string.IsNullOrEmpty(text) || mask == null || mask.Length != text.Length)
            {
                return false;
            }
            if (offset < 0)
            {
                offset = 0;
            }
            for (int i = offset; i < text.Length; i++)
            {
                if (mask[i] && IsOpener(text[i]))
                {
                    open = i;
                    close = FindClose(text, mask, i);
                    mismatch = close < 0;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 统一入口：光标在括号上 → 高亮它和配对；否则 → 包住光标的那一对；
        /// 再否则 → 光标右侧最近的一对。三种情况覆盖了"任何位置都有括号提示"。
        /// </summary>
        public static bool ResolveHighlight(string text, bool[] mask, int caretOffset,
            out int open, out int close, out bool mismatch)
        {
            if (TryMatch(text, mask, caretOffset, out open, out close, out mismatch))
            {
                return true;
            }
            if (FindEnclosing(text, mask, caretOffset, out open, out close, out mismatch))
            {
                return true;
            }
            return FindAhead(text, mask, caretOffset, out open, out close, out mismatch);
        }
    }
}
