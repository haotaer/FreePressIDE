using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FreePressIde.Themes;

namespace FreePressIde.Xaml
{
    /// <summary>图片资源预览：滚轮缩放，拖动平移，显示文件信息。</summary>
    public sealed class ImageViewerWindow : Window
    {
        private readonly Image _image;
        private readonly TextBlock _info;
        private Point _lastPos;

        public ImageViewerWindow(string imagePath)
        {
            Title = "图片预览 - " + Path.GetFileName(imagePath);
            Width = 640;
            Height = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            var grid = new System.Windows.Controls.Grid();
            _image = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(8) };
            var scroll = new System.Windows.Controls.ScrollViewer
            {
                HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto
            };
            scroll.Content = _image;

            _info = new TextBlock
            {
                Padding = new Thickness(8),
                // Foreground 交给主题（深色下 DarkSlateGray 基本看不清）
                VerticalAlignment = VerticalAlignment.Bottom
            };
            IdeTheme.ForeDim(_info);

            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(imagePath, UriKind.Absolute);
                bmp.EndInit();
                _image.Source = bmp;
                var fi = new FileInfo(imagePath);
                _info.Text = string.Format("{0}  |  {1}×{2} px  |  {3} KB",
                    Path.GetExtension(imagePath).ToUpperInvariant().TrimStart('.'),
                    bmp.PixelWidth, bmp.PixelHeight, fi.Length / 1024);
            }
            catch (Exception ex)
            {
                _info.Text = "无法加载图片: " + ex.Message;
            }

            grid.Children.Add(scroll);
            grid.Children.Add(_info);
            Content = grid;

            // 滚轮缩放
            _image.MouseWheel += (s, e) =>
            {
                double scale = e.Delta > 0 ? 1.1 : 0.9;
                if (_image.LayoutTransform is ScaleTransform st)
                {
                    double nx = Math.Max(0.05, st.ScaleX * scale);
                    st.ScaleX = nx;
                    st.ScaleY = nx;
                }
                else
                {
                    _image.LayoutTransform = new ScaleTransform(scale, scale);
                }
                e.Handled = true;
            };
            // 拖动平移（通过滚动条自动跟随）
            _image.MouseMove += (s, e) =>
            {
                if (e.LeftButton == MouseButtonState.Pressed)
                {
                    Point p = e.GetPosition(_image);
                    Vector d = p - _lastPos;
                    scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - d.X);
                    scroll.ScrollToVerticalOffset(scroll.VerticalOffset - d.Y);
                    _lastPos = p;
                }
            };
            _image.MouseLeftButtonDown += (s, e) => { _lastPos = e.GetPosition(_image); _image.CaptureMouse(); };
            _image.MouseLeftButtonUp += (s, e) => { _image.ReleaseMouseCapture(); };
        }
    }
}
