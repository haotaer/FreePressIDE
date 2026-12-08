using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace FreePressIde.Editing
{
    /// <summary>
    /// 光标所在行底色。<see cref="KnownLayer.Background"/> 层，画在最底下，
    /// 不干扰括号高亮（Selection 层）和波浪线（文字层），和 VS Code 的 currentLine 一致。
    /// </summary>
    public sealed class CaretLineRenderer : IBackgroundRenderer
    {
        private readonly TextView _textView;
        private int _line = -1;
        private Brush _fill = new SolidColorBrush(Color.FromArgb(0x1A, 0x80, 0x80, 0x80));

        public CaretLineRenderer(TextView textView)
        {
            _textView = textView;
        }

        public KnownLayer Layer
        {
            get { return KnownLayer.Background; }
        }

        public void SetColors(Color accent)
        {
            _fill = new SolidColorBrush(Color.FromArgb(0x1C, accent.R, accent.G, accent.B));
            _fill.Freeze();
            Redraw();
        }

        public void Update(int line)
        {
            if (_line == line)
            {
                return;
            }
            _line = line;
            Redraw();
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
            if (textView == null || drawingContext == null || _line <= 0)
            {
                return;
            }
            TextDocument document = textView.Document;
            if (document == null || _line > document.LineCount)
            {
                return;
            }
            var line = document.GetLineByNumber(_line);
            // 空行 Length=0，给个最小长度才能画出一条可见的横带
            var segment = new TextSegment { StartOffset = line.Offset, Length = Math.Max(1, line.Length) };
            try
            {
                foreach (Rect rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                {
                    var band = new Rect(0, rect.Top, Math.Max(textView.ActualWidth, rect.Right), rect.Height);
                    drawingContext.DrawRectangle(_fill, null, band);
                }
            }
            catch
            {
                // 视觉行未生成（极端滚动位置）时忽略，下一次重绘会补上
            }
        }
    }

    /// <summary>
    /// 当前单词高亮：把光标所在标识符在全文里的其它出现位置刷底色，
    /// 读代码时一眼看出这个变量/函数在哪些地方被用到（VS Code 的 occurrencesHighlight）。
    /// </summary>
    public sealed class WordHighlightRenderer : IBackgroundRenderer
    {
        private const int MaxHits = 400;

        private readonly TextView _textView;
        private readonly List<TextSegment> _hits = new List<TextSegment>();
        private string _word;
        private Brush _fill = new SolidColorBrush(Color.FromArgb(0x33, 0x80, 0x80, 0x80));
        private Pen _pen;

        public WordHighlightRenderer(TextView textView)
        {
            _textView = textView;
        }

        public KnownLayer Layer
        {
            get { return KnownLayer.Selection; }
        }

        public void SetColors(Color accent)
        {
            // 比括号高亮淡一档：同屏可能出现十几个，太重会糊成一片
            _fill = new SolidColorBrush(Color.FromArgb(0x24, accent.R, accent.G, accent.B));
            _fill.Freeze();
            _pen = new Pen(new SolidColorBrush(Color.FromArgb(0x40, accent.R, accent.G, accent.B)), 1);
            _pen.Freeze();
            Redraw();
        }

        /// <summary>设置要高亮的单词；传空或只出现一次时不画。</summary>
        public void Update(string word, bool force = false)
        {
            if (!force && string.Equals(_word, word, StringComparison.Ordinal))
            {
                return;
            }
            _word = word;
            _hits.Clear();
            TextDocument document = _textView != null ? _textView.Document : null;
            if (document != null && !string.IsNullOrEmpty(word) && word.Length >= 2)
            {
                try
                {
                    string pattern = "(?<![\\w\\-?!*+/<>=])" + Regex.Escape(word) + "(?![\\w\\-?!*+/<>=])";
                    foreach (Match match in Regex.Matches(document.Text, pattern))
                    {
                        if (_hits.Count >= MaxHits)
                        {
                            break;
                        }
                        _hits.Add(new TextSegment { StartOffset = match.Index, Length = match.Length });
                    }
                }
                catch
                {
                }
            }
            // 只出现一次（就是光标自己那一处）时没必要画
            if (_hits.Count <= 1)
            {
                _hits.Clear();
            }
            Redraw();
        }

        public void Clear()
        {
            Update(null, true);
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
            if (textView == null || drawingContext == null || _hits.Count == 0 || !textView.VisualLinesValid)
            {
                return;
            }
            foreach (TextSegment segment in _hits)
            {
                try
                {
                    foreach (Rect rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                    {
                        Rect inflate = rect;
                        inflate.Inflate(0.5, 0.5);
                        drawingContext.DrawRoundedRectangle(_fill, _pen, inflate, 2, 2);
                    }
                }
                catch
                {
                }
            }
        }
    }

    /// <summary>
    /// 诊断底色：把"出问题的代码段"整段刷红（错误）/ 刷黄（警告）。
    /// 原来只有一条波浪线，问题是代码一长根本看不见；语法错误要求"立即红底"，
    /// 所以这里走 Background 层，在文字下面铺半透明色，不挡字形。
    /// </summary>
    public sealed class DiagnosticBackgroundRenderer : IBackgroundRenderer
    {
        private readonly TextView _textView;
        private readonly List<TextSegment> _errors = new List<TextSegment>();
        private readonly List<TextSegment> _warnings = new List<TextSegment>();
        private readonly List<TextSegment> _lines = new List<TextSegment>();
        private Brush _errorFill = new SolidColorBrush(Color.FromArgb(0x38, 0xE5, 0x14, 0x00));
        private Brush _warningFill = new SolidColorBrush(Color.FromArgb(0x28, 0xCC, 0xA7, 0x00));
        private Brush _lineFill = new SolidColorBrush(Color.FromArgb(0x38, 0xE5, 0x14, 0x00));

        public DiagnosticBackgroundRenderer(TextView textView)
        {
            _textView = textView;
            _errorFill.Freeze();
            _warningFill.Freeze();
            _lineFill.Freeze();
        }

        public KnownLayer Layer
        {
            get { return KnownLayer.Background; }
        }

        /// <summary>当前需要画底色的范围（自测用）。</summary>
        public int SegmentCount
        {
            get { return _errors.Count + _warnings.Count + _lines.Count; }
        }

        /// <summary>设置诊断范围。startOffset/length 是文档偏移，isError 决定红/黄。</summary>
        public void Set(IEnumerable<DiagRange> ranges)
        {
            _errors.Clear();
            _warnings.Clear();
            if (ranges != null)
            {
                foreach (DiagRange range in ranges)
                {
                    if (range == null || range.Length <= 0)
                    {
                        continue;
                    }
                    var segment = new TextSegment
                    {
                        StartOffset = Math.Max(0, range.StartOffset),
                        Length = Math.Max(1, range.Length)
                    };
                    (range.IsError ? _errors : _warnings).Add(segment);
                }
            }
            Redraw();
        }

        /// <summary>单独标一条"出错的整行"（运行期错误跳转后高亮现场）。</summary>
        public void SetErrorLines(IEnumerable<TextSegment> lines)
        {
            _lines.Clear();
            if (lines != null)
            {
                foreach (TextSegment segment in lines)
                {
                    if (segment != null && segment.Length > 0)
                    {
                        _lines.Add(segment);
                    }
                }
            }
            Redraw();
        }

        public void Clear()
        {
            _errors.Clear();
            _warnings.Clear();
            _lines.Clear();
            Redraw();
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
            DrawSegments(textView, drawingContext, _warnings, _warningFill);
            DrawSegments(textView, drawingContext, _errors, _errorFill);
            DrawSegments(textView, drawingContext, _lines, _lineFill);
        }

        private static void DrawSegments(TextView textView, DrawingContext context,
            List<TextSegment> segments, Brush fill)
        {
            for (int i = 0; i < segments.Count; i++)
            {
                try
                {
                    foreach (Rect rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segments[i]))
                    {
                        context.DrawRectangle(fill, null, rect);
                    }
                }
                catch
                {
                    // 视觉行还没生成（极端滚动位置）时跳过，下一次重绘会补上
                }
            }
        }
    }

    /// <summary>一段要刷底色的范围。</summary>
    public sealed class DiagRange
    {
        public int StartOffset;
        public int Length;
        public bool IsError;

        public DiagRange(int startOffset, int length, bool isError)
        {
            StartOffset = startOffset;
            Length = length;
            IsError = isError;
        }
    }
}
