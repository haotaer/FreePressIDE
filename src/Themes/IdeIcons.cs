using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FreePressIde.Themes
{
    /// <summary>
    /// 应用图标。ico 里有多档尺寸（16/24/32/48/64/128/256），
    /// 这里挑最大的那一帧给 Window.Icon —— 直接 BitmapImage 会取到 16x16，
    /// 任务栏/Alt+Tab 上会糊。
    ///
    /// 资源路径固定为 assets/FreePress.ico（csproj 里 ApplicationIcon + Resource 双注册），
    /// 换图标只换文件、不动代码。
    /// </summary>
    public static class IdeIcons
    {
        private const string PackUri = "pack://application:,,,/assets/FreePress.ico";

        private static ImageSource _appIcon;
        private static bool _tried;

        /// <summary>应用图标（最大帧）。资源缺失时返回 null，调用方忽略即可。</summary>
        public static ImageSource AppIcon
        {
            get
            {
                if (!_tried)
                {
                    _tried = true;
                    try
                    {
                        var decoder = new IconBitmapDecoder(
                            new Uri(PackUri, UriKind.Absolute),
                            BitmapCreateOptions.None,
                            BitmapCacheOption.OnLoad);
                        BitmapFrame best = decoder.Frames
                            .OrderByDescending(f => f.PixelWidth * f.PixelHeight)
                            .FirstOrDefault();
                        if (best != null)
                        {
                            best.Freeze();
                            _appIcon = best;
                        }
                    }
                    catch
                    {
                        _appIcon = null;
                    }
                }
                return _appIcon;
            }
        }

        /// <summary>给窗口设图标（失败不影响窗口显示）。</summary>
        public static void ApplyTo(Window window)
        {
            if (window == null)
            {
                return;
            }
            ImageSource icon = AppIcon;
            if (icon != null)
            {
                try
                {
                    window.Icon = icon;
                }
                catch
                {
                }
            }
        }
    }
}
