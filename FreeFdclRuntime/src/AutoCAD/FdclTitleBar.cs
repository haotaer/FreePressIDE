using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// 让 ODCL 表单的**系统标题栏**跟主题同色。
    ///
    /// 优先反射共享实现 FreePress.Theme.ThemedTitleBar（Win11 走 DWM 原生着色，
    /// 老系统走自绘 WindowChrome，全站口径一致；标题栏色 = 主题背景色）；
    /// 反射不到就直接调 DWM（Win11 22H2+ 支持 DWMWA_CAPTION_COLOR）。
    /// </summary>
    internal static class FdclTitleBar
    {
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_TEXT_COLOR = 36;

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        public static void Apply(Window window, FdclTheme theme)
        {
            if (window == null) return;

            Color caption = theme != null ? theme.Background : Color.FromRgb(0x1E, 0x1E, 0x1E);
            Color text = theme != null ? FdclSharedTheme.ContrastText(caption) : Colors.White;
            Color border = theme != null ? theme.Border : caption;
            bool isDark = FdclSharedTheme.Luminance(caption) < 0.5;

            if (ApplyShared(window, caption, text, isDark)) return;
            ApplyDwm(window, caption, text, border, isDark);
        }

        private static bool ApplyShared(Window window, Color caption, Color text, bool isDark)
        {
            try
            {
                Type type = FdclSharedTheme.FindType("FreePress.Theme.ThemedTitleBar");
                if (type == null) return false;
                MethodInfo apply = type.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(Window), typeof(Color), typeof(Color), typeof(bool) }, null);
                if (apply == null) return false;
                apply.Invoke(null, new object[] { window, caption, text, isDark });
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void ApplyDwm(Window window, Color caption, Color text, Color border, bool isDark)
        {
            IntPtr hwnd;
            try { hwnd = new WindowInteropHelper(window).Handle; }
            catch { return; }

            if (hwnd == IntPtr.Zero)
            {
                // 构造期还没句柄：等 SourceInitialized 之后补设
                EventHandler once = null;
                once = delegate(object sender, EventArgs e)
                {
                    window.SourceInitialized -= once;
                    try { Paint(new WindowInteropHelper(window).Handle, caption, text, border, isDark); }
                    catch { }
                };
                window.SourceInitialized += once;
                return;
            }
            Paint(hwnd, caption, text, border, isDark);
        }

        private static void Paint(IntPtr hwnd, Color caption, Color text, Color border, bool isDark)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                int dark = isDark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, 4);

                int captionRef = ToColorRef(caption);
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionRef, 4);

                int textRef = ToColorRef(text);
                DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref textRef, 4);

                int borderRef = ToColorRef(border);
                DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderRef, 4);
            }
            catch
            {
            }
        }

        /// <summary>COLORREF：0x00BBGGRR。</summary>
        private static int ToColorRef(Color color)
        {
            return (color.B << 16) | (color.G << 8) | color.R;
        }
    }
}
