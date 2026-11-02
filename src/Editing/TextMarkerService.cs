using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace FreePressIde.Editing
{
    [Flags]
    public enum TextMarkerTypes
    {
        None = 0,
        SquigglyUnderline = 1,
        NormalUnderline = 2,
        Highlighted = 4
    }

    public interface ITextMarker
    {
        bool IsDeleted { get; }
        int StartOffset { get; }
        int EndOffset { get; }
        void Delete();
        System.Windows.Media.Color? BackgroundColor { get; set; }
        System.Windows.Media.Color? ForegroundColor { get; set; }
        System.Windows.Media.Color? MarkerColor { get; set; }
        object Tag { get; set; }
        object ToolTip { get; set; }
        void Replace(int offset, int length);
        TextMarkerTypes MarkerTypes { get; set; }
        TextMarkerTypes MarkerType { get; }
        int Offset { get; }
        int Length { get; }
        object SaveToRegistry();
        void UpdateRegistry();
    }

    public interface ITextMarkerService
    {
        ITextMarker Create(int startOffset, int length);
        ITextMarker Create(int startOffset, int length, object tag);
        System.Collections.Generic.IEnumerable<ITextMarker> GetMarkersAtOffset(int offset);
        System.Collections.Generic.IEnumerable<ITextMarker> GetMarkersAtSegment(ISegment segment);
        System.Collections.Generic.IEnumerable<ITextMarker> GetMarkersAtSegment(int offset, int length);
        void RemoveAll(Predicate<ITextMarker> predicate);
    }

    /// <summary>错误/警告标记服务：在编辑器的视觉层画下划线标记（参考 AvalonEdit/SharpDevelop 开源实现）。</summary>
    public sealed class TextMarkerService : ITextMarkerService, IBackgroundRenderer
    {
        private readonly TextView _textView;
        private readonly TextDocument _document;
        private readonly List<ITextMarker> _markers = new List<ITextMarker>();

        public TextMarkerService(TextDocument document, TextView textView)
        {
            _document = document;
            _textView = textView;
            _textView.BackgroundRenderers.Add(this);
        }

        public KnownLayer Layer => KnownLayer.Selection;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            DrawGroup(textView, drawingContext, "error", Color.FromRgb(0xE5, 0x14, 0x00));
            DrawGroup(textView, drawingContext, "warning", Color.FromRgb(0xC0, 0x99, 0x00));
            DrawFilledGroup(textView, drawingContext, "breakpoint", Color.FromRgb(0xE0, 0x5B, 0x5B));
            DrawFilledGroup(textView, drawingContext, "currentline", Color.FromRgb(0xFF, 0xEE, 0xB0));
        }

        /// <summary>画整行背景（断点红底 / 当前执行行黄底）。</summary>
        private void DrawFilledGroup(TextView textView, DrawingContext drawingContext, string tagKey, Color color)
        {
            var builder = new BackgroundGeometryBuilder { AlignToWholePixels = true, CornerRadius = 2 };
            bool any = false;
            foreach (ITextMarker m in _markers)
            {
                if (m.IsDeleted || m.MarkerColor == null || !Equals(m.Tag, tagKey) || m.EndOffset <= m.Offset)
                {
                    continue;
                }
                builder.AddSegment(textView, new TextSegment { StartOffset = m.StartOffset, Length = m.Length });
                any = true;
            }
            if (!any)
            {
                return;
            }
            Geometry geo = builder.CreateGeometry();
            if (geo == null)
            {
                return;
            }
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            drawingContext.DrawGeometry(brush, null, geo);
        }

        private void DrawGroup(TextView textView, DrawingContext drawingContext, string tagKey, Color color)
        {
            var builder = new BackgroundGeometryBuilder { AlignToWholePixels = true, CornerRadius = 2 };
            bool any = false;
            foreach (ITextMarker m in _markers)
            {
                if (m.IsDeleted || m.MarkerColor == null || !Equals(m.Tag, tagKey) || m.EndOffset <= m.Offset)
                {
                    continue;
                }
                builder.AddSegment(textView, new TextSegment { StartOffset = m.StartOffset, Length = m.Length });
                any = true;
            }
            if (!any)
            {
                return;
            }
            Geometry geo = builder.CreateGeometry();
            if (geo == null)
            {
                return;
            }
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            var pen = new Pen(brush, 1.5);
            pen.Freeze();
            drawingContext.DrawGeometry(null, pen, geo);
        }

        public ITextMarker Create(int startOffset, int length)
        {
            return Create(startOffset, length, null);
        }

        public ITextMarker Create(int startOffset, int length, object tag)
        {
            var marker = new TextMarker(_document, startOffset, length) { Tag = tag };
            _markers.Add(marker);
            Redraw();
            return marker;
        }

        public IEnumerable<ITextMarker> GetMarkersAtOffset(int offset)
        {
            return _markers.Where(m => m.StartOffset <= offset && m.EndOffset >= offset).ToList();
        }

        public IEnumerable<ITextMarker> GetMarkersAtSegment(ISegment segment)
        {
            return GetMarkersAtSegment(segment.Offset, segment.Length);
        }

        public IEnumerable<ITextMarker> GetMarkersAtSegment(int offset, int length)
        {
            int end = offset + length;
            return _markers.Where(m => m.EndOffset >= offset && m.StartOffset <= end).ToList();
        }

        public void RemoveAll(Predicate<ITextMarker> predicate)
        {
            int removed = _markers.RemoveAll(predicate);
            if (removed > 0)
            {
                Redraw();
            }
        }

        private void Redraw()
        {
            _textView.InvalidateLayer(Layer);
        }
    }

    /// <summary>单个标记（错误/警告）。</summary>
    public sealed class TextMarker : ITextMarker
    {
        private readonly TextDocument _document;
        private int _startOffset;
        private int _length;

        public TextMarker(TextDocument document, int startOffset, int length)
        {
            _document = document;
            _startOffset = startOffset;
            _length = length;
        }

        public bool IsDeleted { get; private set; }

        public int StartOffset => _startOffset;
        public int EndOffset => _startOffset + _length;

        public void Delete()
        {
            IsDeleted = true;
        }

        public Color? BackgroundColor { get; set; }
        public Color? ForegroundColor { get; set; }
        public Color? MarkerColor { get; set; }
        public object Tag { get; set; }
        public object ToolTip { get; set; }

        public void Replace(int offset, int length)
        {
            _startOffset = offset;
            _length = length;
        }

        public TextMarkerTypes MarkerTypes { get; set; }
        public TextMarkerTypes MarkerType => MarkerTypes;

        public int Offset => _startOffset;
        public int Length => _length;

        public object SaveToRegistry() => null;
        public void UpdateRegistry() { }
    }
}
