﻿﻿﻿using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/editor/browser/viewParts/minimap/minimap.ts
    //  VS Code 的 Minimap 是编辑器右侧的代码缩略图，用 1~4px 宽的色块
    //  表示每行代码的 token 颜色，点击/拖拽可快速跳转到对应位置。
    //
    //  本实现用 WPF Canvas + 逐行色块渲染，保持与 AvalonEdit TextEditor 同步：
    //    · 文档变化 → 重新渲染缩略图色块
    //    · 滚动 → 同步滑块位置
    //    · 点击/拖拽 → 跳转到对应行
    //    · 选中区域高亮 → 缩略图上同步标记
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 代码缩略图控件。对应 VS Code 的 Minimap。
    /// 在编辑器右侧渲染整个文档的缩略视图，支持点击跳转和滑块拖拽。
    /// </summary>
    public sealed class MinimapControl : Control
    {
        private TextEditor _editor;
        private Canvas _canvas;
        private ScrollBar _slider;
        private DispatcherTimer _renderTimer;
        private bool _isDragging;
        private double _renderScale = 2.0; // 每行色块高度(px)
        private double _charWidth = 1.5;   // 每字符宽度(px)
        private const double SliderWidth = 3.0;
        private const double MaxMinimapWidth = 120.0;

        static MinimapControl()
        {
            DefaultStyleKeyProperty.OverrideMetadata(
                typeof(MinimapControl),
                new FrameworkPropertyMetadata(typeof(MinimapControl)));
        }

        /// <summary>创建缩略图控件。</summary>
        public MinimapControl()
        {
            Focusable = false;
            ClipToBounds = true;

            _canvas = new Canvas
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };

            _slider = new ScrollBar
            {
                Width = SliderWidth,
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Right,
                SmallChange = 1,
                LargeChange = 10
            };
            _slider.Scroll += OnSliderScroll;

            AddVisualChild(_canvas);
            AddVisualChild(_slider);
        }

        /// <summary>将缩略图绑定到编辑器。</summary>
        public void Attach(TextEditor editor)
        {
            if (_editor != null)
            {
                Detach();
            }

            _editor = editor;
            if (_editor == null) return;

            _editor.Document.TextChanged += OnDocumentChanged;
            _editor.TextArea.TextView.VisualLinesChanged += OnScrollChanged;
            _editor.TextArea.Caret.PositionChanged += OnCaretMoved;
            _editor.TextArea.SelectionChanged += OnSelectionChanged;

            _renderTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _renderTimer.Tick += (s, e) => { _renderTimer.Stop(); RenderMinimap(); };

            ScheduleRender();
        }

        /// <summary>解绑编辑器。</summary>
        public void Detach()
        {
            if (_editor != null)
            {
                _editor.Document.TextChanged -= OnDocumentChanged;
                _editor.TextArea.TextView.VisualLinesChanged -= OnScrollChanged;
                _editor.TextArea.Caret.PositionChanged -= OnCaretMoved;
                _editor.TextArea.SelectionChanged -= OnSelectionChanged;
                _editor = null;
            }
            if (_renderTimer != null)
            {
                _renderTimer.Stop();
                _renderTimer = null;
            }
            _canvas.Children.Clear();
        }

        private void OnDocumentChanged(object sender, EventArgs e)
        {
            ScheduleRender();
        }

        private void OnScrollChanged(object sender, EventArgs e)
        {
            UpdateSliderPosition();
        }

        private void OnCaretMoved(object sender, EventArgs e)
        {
            UpdateSliderPosition();
        }

        private void OnSelectionChanged(object sender, EventArgs e)
        {
            ScheduleRender();
        }

        private void ScheduleRender()
        {
            if (_renderTimer != null)
            {
                _renderTimer.Stop();
                _renderTimer.Start();
            }
        }

        /// <summary>重新渲染缩略图。</summary>
        private void RenderMinimap()
        {
            if (_editor == null || _editor.Document == null) return;

            _canvas.Children.Clear();

            var doc = _editor.Document;
            int lineCount = doc.LineCount;
            if (lineCount == 0) return;

            double availableHeight = ActualHeight > 0 ? ActualHeight : _editor.ActualHeight;
            double availableWidth = ActualWidth > 0 ? ActualWidth - SliderWidth : MaxMinimapWidth - SliderWidth;

            // 计算缩放比：文档总高度与可视区高度
            double docHeight = lineCount * _renderScale;
            double viewportHeight = _editor.ViewportHeight;
            double contentHeight = Math.Max(docHeight, viewportHeight);

            // 获取高亮信息用于着色
            var highlighting = _editor.TextArea.TextView;
            var highlighter = _editor.Document is TextDocument td
                ? _editor.SyntaxHighlighting as IHighlightingDefinition
                : null;

            // 当前可视区在文档中的偏移（用于决定渲染范围）
            double scrollOffset = _editor.VerticalOffset;
            int firstVisibleLine = Math.Max(1, (int)(scrollOffset / _editor.FontSize) + 1);
            int visibleLineCount = (int)(_editor.ViewportHeight / _editor.FontSize) + 1;

            // 渲染范围：多渲染一些行以预加载
            int renderStart = Math.Max(1, firstVisibleLine - visibleLineCount);
            int renderEnd = Math.Min(lineCount, firstVisibleLine + visibleLineCount * 3);

            // 选中区域高亮
            var selections = _editor.TextArea.Selection;
            var bgBrush = TryGetThemeBrush(IdeTheme.BackgroundKey, Brushes.Transparent);

            // 绘制每行色块
            for (int line = renderStart; line <= renderEnd; line++)
            {
                var docLine = doc.GetLineByNumber(line);
                string text = doc.GetText(docLine);
                double y = (line - 1) * _renderScale;

                // 根据高亮着色每行
                Color lineColor = GetLineColor(text, line);
                var rect = new System.Windows.Shapes.Rectangle
                {
                    Width = Math.Min(availableWidth, text.Length * _charWidth),
                    Height = _renderScale - 0.3,
                    Fill = new SolidColorBrush(lineColor),
                    Opacity = 0.8
                };
                Canvas.SetLeft(rect, 0);
                Canvas.SetTop(rect, y);
                _canvas.Children.Add(rect);
            }

            // 绘制选区高亮
            if (!selections.IsEmpty)
            {
                foreach (var segment in selections.Segments)
                {
                    int startLine = doc.GetLineByOffset(segment.StartOffset).LineNumber;
                    int endLine = doc.GetLineByOffset(segment.EndOffset).LineNumber;
                    double yStart = (startLine - 1) * _renderScale;
                    double yEnd = endLine * _renderScale;
                    var selRect = new System.Windows.Shapes.Rectangle
                    {
                        Width = availableWidth,
                        Height = yEnd - yStart,
                        Fill = new SolidColorBrush(Color.FromArgb(60, 80, 140, 255)),
                        Opacity = 0.5
                    };
                    Canvas.SetLeft(selRect, 0);
                    Canvas.SetTop(selRect, yStart);
                    _canvas.Children.Add(selRect);
                }
            }

            UpdateSliderPosition();
        }

        /// <summary>根据行内容推断缩略图色块颜色。</summary>
        private Color GetLineColor(string text, int line)
        {
            if (string.IsNullOrEmpty(text)) return Color.FromRgb(0x1E, 0x1E, 0x1E);

            // 简单启发式：注释行用绿色，关键字行用蓝色，字符串用橙色，其余用浅灰
            string trimmed = text.TrimStart();
            if (trimmed.StartsWith(";") || trimmed.StartsWith("//") || trimmed.StartsWith("'"))
                return Color.FromRgb(0x6A, 0x99, 0x55);
            if (trimmed.StartsWith("(") || trimmed.StartsWith("(defun") || trimmed.StartsWith("(def"))
                return Color.FromRgb(0x56, 0x9C, 0xD6);
            if (trimmed.StartsWith("\""))
                return Color.FromRgb(0xCE, 0x91, 0x78);

            // 行首字母 → 浅蓝偏暗
            return Color.FromRgb(0xD4, 0xD4, 0xD4);
        }

        /// <summary>更新滑块位置（跟随编辑器滚动）。</summary>
        private void UpdateSliderPosition()
        {
            if (_editor == null || _slider == null) return;

            double docHeight = _editor.ExtentHeight;
            double viewportHeight = _editor.ViewportHeight;
            if (docHeight <= viewportHeight) return;

            double ratio = _editor.VerticalOffset / (docHeight - viewportHeight);
            double sliderHeight = Math.Max(20, (viewportHeight / docHeight) * ActualHeight);
            double sliderY = ratio * (ActualHeight - sliderHeight);

            _slider.Height = sliderHeight;
            Canvas.SetTop(_slider, sliderY);
        }

        private void OnSliderScroll(object sender, ScrollEventArgs e)
        {
            if (_editor == null) return;
            double docHeight = _editor.ExtentHeight;
            double viewportHeight = _editor.ViewportHeight;
            if (docHeight <= viewportHeight) return;

            double ratio = e.NewValue / (docHeight - viewportHeight);
            _editor.ScrollToVerticalOffset(ratio * (docHeight - viewportHeight));
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            ScheduleRender();
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            if (_editor == null) return;
            _isDragging = true;
            CaptureMouse();
            JumpToPosition(e.GetPosition(this));
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_isDragging)
            {
                JumpToPosition(e.GetPosition(this));
                e.Handled = true;
            }
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            _isDragging = false;
            ReleaseMouseCapture();
        }

        /// <summary>点击缩略图跳转到对应行。</summary>
        private void JumpToPosition(Point pos)
        {
            if (_editor == null || _editor.Document == null) return;
            int line = Math.Max(1, Math.Min(_editor.Document.LineCount, (int)(pos.Y / _renderScale) + 1));
            _editor.ScrollToLine(line);
        }

        private Brush TryGetThemeBrush(string key, Brush fallback)
        {
            try
            {
                var brush = _editor?.TryFindResource(key) as Brush;
                return brush ?? fallback;
            }
            catch
            {
                return fallback;
            }
        }

        protected override int VisualChildrenCount => 2;

        protected override Visual GetVisualChild(int index)
        {
            if (index == 0) return _canvas;
            if (index == 1) return _slider;
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _canvas.Arrange(new Rect(0, 0, finalSize.Width - SliderWidth, finalSize.Height));
            _slider.Arrange(new Rect(finalSize.Width - SliderWidth, 0, SliderWidth, finalSize.Height));
            return finalSize;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            double w = Math.Min(MaxMinimapWidth, availableSize.Width > 0 ? availableSize.Width : MaxMinimapWidth);
            double h = availableSize.Height > 0 ? availableSize.Height : 400;
            return new Size(w, h);
        }
    }
}
