using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace FreePressIde.Editing
{
    // ── Zone Widget ───────────────────────────────────────────────────
    // 对应 VS Code: editor/contrib/zoneWidget/browser/zoneWidget.ts
    // 在编辑器中显示一个浮动的区域窗口（如 Peek Definition）

    public sealed class ZoneWidget : Border
    {
        private readonly TextEditor _editor;
        private Panel _container;
        private ContentControl _contentHost;
        private double _height = 200;
        private int _anchorLine = 1;

        public double Height
        {
            get => _height;
            set { _height = value; UpdatePosition(); }
        }

        public int AnchorLine
        {
            get => _anchorLine;
            set { _anchorLine = value; UpdatePosition(); }
        }

        public ZoneWidget(TextEditor editor)
        {
            _editor = editor;
            Background = new SolidColorBrush(Color.FromRgb(37, 37, 38));
            BorderBrush = new SolidColorBrush(Color.FromRgb(60, 60, 60));
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(4);
            Visibility = Visibility.Collapsed;

            _contentHost = new ContentControl
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch
            };
            Child = _contentHost;

            // Close on Escape
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Hide(); };
        }

        public void SetContent(object content)
        {
            _contentHost.Content = content;
        }

        public void Attach(Panel container)
        {
            _container = container;
            container.Children.Add(this);
            _editor.TextArea.Caret.PositionChanged += (s, e) => { /* keep anchor */ };
        }

        public void Show(int line)
        {
            _anchorLine = line;
            Visibility = Visibility.Visible;
            UpdatePosition();
        }

        public void Hide()
        {
            Visibility = Visibility.Collapsed;
        }

        private void UpdatePosition()
        {
            if (Visibility != Visibility.Visible || _container == null) return;

            var vl = _editor.TextArea.TextView.GetVisualLine(_anchorLine);
            if (vl == null) return;

            var pos = vl.GetVisualPosition(0, VisualYPosition.TextBottom);
            var scrollOffset = _editor.VerticalOffset;

            Margin = new Thickness(0, pos.Y + 2, 0, 0);
            Width = _editor.ActualWidth - 16;
            Height = _height;
            HorizontalAlignment = HorizontalAlignment.Stretch;
        }
    }

    // ── Peek View Widget ──────────────────────────────────────────────
    // 对应 VS Code: editor/contrib/peekView/browser/peekView.ts

    public sealed class PeekViewWidget : UserControl
    {
        private readonly TextEditor _editor;
        private ZoneWidget _zone;
        private Grid _layout;
        private Border _header;
        private TextBlock _titleBlock;
        private ContentControl _bodyHost;
        private Button _closeBtn;

        public string Title
        {
            get => _titleBlock.Text;
            set => _titleBlock.Text = value;
        }

        public PeekViewWidget(TextEditor editor)
        {
            _editor = editor;
            BuildUi();
        }

        private void BuildUi()
        {
            _layout = new Grid();
            _layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
            _layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Header
            _header = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(45, 45, 45)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(60, 60, 60)),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            var headerPanel = new DockPanel { LastChildFill = true };

            _closeBtn = new Button
            {
                Content = "x",
                Width = 22,
                Height = 22,
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                Foreground = Brushes.LightGray
            };
            _closeBtn.Click += (s, e) => Hide();
            DockPanel.SetDock(_closeBtn, Dock.Right);

            _titleBlock = new TextBlock
            {
                Foreground = Brushes.LightGray,
                VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(8, 0, 0, 0)
            };

            headerPanel.Children.Add(_closeBtn);
            headerPanel.Children.Add(_titleBlock);
            _header.Child = headerPanel;
            Grid.SetRow(_header, 0);
            _layout.Children.Add(_header);

            // Body
            _bodyHost = new ContentControl();
            Grid.SetRow(_bodyHost, 1);
            _layout.Children.Add(_bodyHost);

            Content = _layout;
        }

        public void SetBody(object content)
        {
            _bodyHost.Content = content;
        }

        public void Show(Panel container, int line, string title)
        {
            if (_zone == null)
            {
                _zone = new ZoneWidget(_editor);
                _zone.Attach(container);
            }
            _zone.SetContent(this);
            Title = title;
            _zone.Show(line);
        }

        public void Hide()
        {
            _zone?.Hide();
        }
    }

    // ── Hover Widget ──────────────────────────────────────────────────
    // 对应 VS Code: editor/contrib/hover/browser/hoverWidget.ts
    // 增强的悬停提示浮窗 UI 组件
    // HoverController 和 HoverInfo 已在 EditorFeaturesLanguage.cs 中定义

    public sealed class HoverPopupWidget : Border
    {
        private StackPanel _contentPanel;
        private TextBlock _signatureBlock;
        private TextBlock _documentationBlock;
        private TextBlock _typeBlock;

        public HoverPopupWidget()
        {
            Background = new SolidColorBrush(Color.FromArgb(245, 37, 37, 38));
            BorderBrush = new SolidColorBrush(Color.FromRgb(90, 90, 90));
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(4);
            Padding = new Thickness(8);
            MaxWidth = 500;
            MaxHeight = 300;
            Visibility = Visibility.Collapsed;

            _contentPanel = new StackPanel { Orientation = Orientation.Vertical };

            _signatureBlock = new TextBlock
            {
                Foreground = Brushes.White,
                FontFamily = new FontFamily("Consolas"),
                TextWrapping = TextWrapping.Wrap
            };
            _contentPanel.Children.Add(_signatureBlock);

            _typeBlock = new TextBlock
            {
                Foreground = new SolidColorBrush(Color.FromRgb(156, 220, 254)),
                FontFamily = new FontFamily("Consolas"),
                Margin = new Thickness(0, 2, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            _contentPanel.Children.Add(_typeBlock);

            _documentationBlock = new TextBlock
            {
                Foreground = Brushes.LightGray,
                Margin = new Thickness(0, 4, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            _contentPanel.Children.Add(_documentationBlock);

            Child = _contentPanel;
        }

        public void Show(string signature, string documentation = null, string typeInfo = null)
        {
            _signatureBlock.Text = signature ?? "";
            _typeBlock.Text = typeInfo ?? "";
            _typeBlock.Visibility = string.IsNullOrEmpty(typeInfo) ? Visibility.Collapsed : Visibility.Visible;
            _documentationBlock.Text = documentation ?? "";
            _documentationBlock.Visibility = string.IsNullOrEmpty(documentation) ? Visibility.Collapsed : Visibility.Visible;
            Visibility = Visibility.Visible;
        }

        public void Hide()
        {
            Visibility = Visibility.Collapsed;
        }
    }

    // HoverController 和 HoverInfo 已在 EditorFeaturesLanguage.cs 中定义
    // 此处定义 HoverPopupData 用于 HoverPopupWidget 的数据模型

    public sealed class HoverPopupData
    {
        public string Signature { get; set; }
        public string Documentation { get; set; }
        public string TypeInfo { get; set; }
    }

    // 此处补充 HoverPopupController —— 基于 HoverPopupWidget 的增强悬停控制器

    public sealed class HoverPopupController
    {
        private readonly TextEditor _editor;
        private HoverPopupWidget _widget;
        private readonly DispatcherTimer _timer;
        private Func<int, HoverPopupData> _provider;
        private int _lastOffset = -1;

        public HoverPopupWidget Widget => _widget;

        public HoverPopupController(TextEditor editor)
        {
            _editor = editor;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _timer.Tick += OnTimerTick;
            _editor.TextArea.TextView.MouseHover += OnMouseHover;
            _editor.TextArea.TextView.MouseHoverStopped += OnMouseHoverStopped;
        }

        public void SetProvider(Func<int, HoverPopupData> provider)
        {
            _provider = provider;
        }

        public void Attach(Panel container)
        {
            _widget = new HoverPopupWidget();
            container.Children.Add(_widget);
        }

        private void OnMouseHover(object sender, MouseEventArgs e)
        {
            _timer.Stop();
            _timer.Start();
        }

        private void OnMouseHoverStopped(object sender, MouseEventArgs e)
        {
            _timer.Stop();
            _widget?.Hide();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            _timer.Stop();
            if (_provider == null || _widget == null) return;

            var pos = _editor.TextArea.TextView.GetPosition(Mouse.GetPosition(_editor.TextArea.TextView));
            if (pos == null) { _widget.Hide(); return; }

            var offset = _editor.Document.GetOffset(pos.Value.Location);
            if (offset == _lastOffset) return;
            _lastOffset = offset;

            var info = _provider(offset);
            if (info == null || (string.IsNullOrEmpty(info.Signature) && string.IsNullOrEmpty(info.Documentation)))
            {
                _widget.Hide();
                return;
            }

            _widget.Show(info.Signature, info.Documentation, info.TypeInfo);
            PositionWidget();
        }

        private void PositionWidget()
        {
            if (_widget == null || _widget.Visibility != Visibility.Visible) return;
            var mousePos = Mouse.GetPosition(_editor.TextArea.TextView);
            _widget.Margin = new Thickness(mousePos.X + 12, mousePos.Y + 16, 0, 0);
        }
    }
}
