using System;
using System.IO;
using System.Text;
using System.Windows.Media.Imaging;
using FreePressIde.Fdcl.AutoCAD;
using FreeFdclHost;

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// 独立宿主进程里的“会话”替身：CAD 版负责派发回 AutoLISP，
    /// 这里统一改成往管道写事件行，由 CAD 侧空闲泵转成 LISP 回调。
    /// </summary>
    internal static class FdclSession
    {
        public static string LogPath = Path.Combine(Path.GetTempPath(), "fdcl-host.log");

        public static void Log(string message)
        {
            try
            {
                File.AppendAllText(LogPath,
                    DateTime.Now.ToString("HH:mm:ss.fff") + "  " + message + Environment.NewLine,
                    Encoding.UTF8);
            }
            catch { }
        }

        public static void DispatchEvent(string handler, string formPath, string closeReason)
        {
            HostIpc.SendEvent(handler, formPath, closeReason);
        }

        public static void RemoveForm(FdclFormHost host)
        {
            // 宿主里不需要登记表，窗口关掉就是结束
        }
    }
}

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>宿主进程的图标加载：只按文件路径读，不去翻 CAD 资源里的图片表。</summary>
    internal static class OdclPictures
    {
        public static BitmapSource LoadIcoBest(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.UriSource = new Uri(path, UriKind.Absolute);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch { return null; }
        }
    }
}

