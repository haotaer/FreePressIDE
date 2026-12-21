using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// 工程图片表读取（位于表单段之后）—— 本项目独立实现。
    ///
    /// 每一项的布局由真实样本逆向确认：
    ///   uint  version;                       // 1 = 早期格式，≥8 = 当前格式
    ///   uint  id;
    ///   version &lt; 8 时先跟 int height、int width（早期格式还写在图标之后）；
    ///   short type;                          // 图片类型号
    ///   type = ICON   → comctl32 图像列表流
    ///   type = BITMAP → 带 'BM' 头的完整位图
    ///   其它类型 → 目前只记录、不再往下跳
    ///
    /// 图标走 CreateStreamOnHGlobal → ImageList_Read → ImageList_GetIcon 还原成 HICON，
    /// 再用 WPF 转 PNG；全程不引用 System.Drawing，HICON 用完即销毁。
    /// </summary>
    internal static class OdclPictures
    {
        // 图片类型号
        public const int PictNone = 0;
        public const int PictBitmap = 1;
        public const int PictMetafile = 2;
        public const int PictEnhMetafile = 3;
        public const int PictDispatch = 4;
        public const int PictIcon = 5;

        /// <summary>图片表里的一项。</summary>
        public sealed class Picture
        {
            public int Id = -1;
            public int Type = -1;
            public int Width;
            public int Height;
            /// <summary>转好的 PNG 字节，WPF 可直接 new BitmapImage。</summary>
            public byte[] Png;
            public string Error;

            public bool Usable { get { return Png != null && Png.Length > 0; } }
        }

        public static string TypeName(int type)
        {
            switch (type)
            {
                case PictNone: return "none";
                case PictBitmap: return "bitmap";
                case PictMetafile: return "metafile";
                case PictEnhMetafile: return "enhmetafile";
                case PictDispatch: return "dispatch";
                case PictIcon: return "icon";
                default: return "type" + type;
            }
        }

        [DllImport("ole32.dll", ExactSpelling = true, PreserveSig = false)]
        private static extern void CreateStreamOnHGlobal(IntPtr hGlobal, [MarshalAs(UnmanagedType.Bool)] bool fDeleteOnRelease, out IStream ppstm);

        [DllImport("comctl32.dll", ExactSpelling = true)]
        private static extern IntPtr ImageList_Read(IStream pstm);

        [DllImport("comctl32.dll", ExactSpelling = true)]
        private static extern IntPtr ImageList_GetIcon(IntPtr himl, int i, uint flags);

        [DllImport("comctl32.dll", ExactSpelling = true)]
        private static extern bool ImageList_Destroy(IntPtr himl);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        // ---------------- 对外入口 ----------------

        /// <summary>读图片表里的一项；到数据末尾时返回 null，why 说明原因。</summary>
        public static Picture ReadOne(byte[] data, ref int pos, out string why)
        {
            var cursor = new PictureCursor(data, pos);
            Picture pic = cursor.Next();
            pos = cursor.At;
            why = cursor.Why;
            return pic;
        }

        // ---------------- 单项解析 ----------------

        /// <summary>
        /// 单项解析器：持有字节数组与读位置，按版本号与类型号走不同分支。
        /// 遇到无法确定长度的类型时，把原因写进 Why 并让调用方停止后续解析（位置已不可知）。
        /// </summary>
        private sealed class PictureCursor
        {
            private readonly byte[] _data;
            private int _at;
            private string _why;

            internal PictureCursor(byte[] data, int start)
            {
                _data = data;
                _at = start;
            }

            internal int At { get { return _at; } }
            internal string Why { get { return _why; } }

            private int Left { get { return _data.Length - _at; } }

            private bool Has(int n) { return _at + n <= _data.Length; }

            private int Int32()
            {
                int v = BitConverter.ToInt32(_data, _at);
                _at += 4;
                return v;
            }

            internal Picture Next()
            {
                if (Left < 8) { _why = "图片表剩余字节不足"; return null; }

                uint version = BitConverter.ToUInt32(_data, _at); _at += 4;
                uint id = BitConverter.ToUInt32(_data, _at); _at += 4;
                var pic = new Picture { Id = (int)id };

                if (version == 1) return Legacy(pic);

                if (version < 8)
                {
                    if (Left < 8) { _why = "图片尺寸越界"; return null; }
                    pic.Height = Int32();
                    pic.Width = Int32();
                }

                if (Left < 2) { _why = "图片类型越界"; return null; }
                short type = BitConverter.ToInt16(_data, _at); _at += 2;
                pic.Type = type;

                if (type < 0)
                {
                    pic.Id = -1;   // 无效项
                    return pic;
                }

                switch (type)
                {
                    case PictIcon: return Icon(pic);
                    case PictNone: return pic;
                    case PictBitmap: return Bitmap(pic);
                    default: return Unsupported(pic);
                }
            }

            /// <summary>早期格式（version = 1）：先图像列表，再补 height/width，没有类型号。</summary>
            private Picture Legacy(Picture pic)
            {
                pic.Type = PictIcon;
                int start = _at;
                int used;
                IntPtr hicon = TakeIcon(_data, start, Left, out used);
                _at = start + used;

                if (Left < 8) { _why = "旧版图片表越界"; return null; }
                pic.Height = Int32();
                pic.Width = Int32();

                if (hicon == IntPtr.Zero) pic.Error = "图像列表读取失败";
                else pic.Png = IconToPng(hicon, out pic.Width, out pic.Height);
                return pic;
            }

            private Picture Icon(Picture pic)
            {
                int start = _at;
                int used;
                IntPtr hicon = TakeIcon(_data, start, Left, out used);
                _at = start + used;

                if (used <= 0)
                {
                    pic.Error = "图标流解析失败";
                    _why = "图标流无法解析（图片 " + pic.Id + "），后续图片位置不可知，停止解析";
                    return pic;
                }
                if (hicon == IntPtr.Zero) pic.Error = "图像列表里没有图标";
                else pic.Png = IconToPng(hicon, out pic.Width, out pic.Height);
                return pic;
            }

            /// <summary>
            /// 位图：前面是 Picture 对象的前缀，正文是完整 BMP 文件。
            /// 用 'BM' 定位起点、读 bfSize 算长度，就能准确跨过这一项。
            /// </summary>
            private Picture Bitmap(Picture pic)
            {
                int from = _at;
                int until = Math.Min(_at + 64, _data.Length);
                int bm = -1;
                for (int i = from; i + 1 < until; i++)
                {
                    if (_data[i] == 0x42 && _data[i + 1] == 0x4D) { bm = i; break; }
                }
                if (bm < 0)
                {
                    pic.Error = "位图数据里找不到 'BM' 头";
                    _why = "图片 " + pic.Id + " 位图格式无法识别，停止解析后续图片";
                    return pic;
                }
                if (bm + 6 > _data.Length)
                {
                    pic.Error = "位图头越界";
                    _why = "图片 " + pic.Id + " 位图头越界，停止解析";
                    return pic;
                }
                int size = BitConverter.ToInt32(_data, bm + 2);
                if (size <= 0 || bm + size > _data.Length)
                {
                    pic.Error = "位图长度异常 bfSize=" + size;
                    _why = "图片 " + pic.Id + " 位图长度异常，停止解析";
                    return pic;
                }

                var bmp = new byte[size];
                Buffer.BlockCopy(_data, bm, bmp, 0, size);
                _at = bm + size;
                pic.Png = BmpToPng(bmp, out pic.Width, out pic.Height);
                if (pic.Png == null) pic.Error = "BMP 解码失败";
                return pic;
            }

            /// <summary>元文件 / 调度对象等：内部长度没有显式前缀，不能安全跨过。</summary>
            private Picture Unsupported(Picture pic)
            {
                string name = TypeName(pic.Type);
                pic.Error = "暂不支持 " + name + " 类型（COleVariant/IPicture 流）";
                _why = "图片 " + pic.Id + " 是 " + name + "，暂不支持，停止解析后续图片";
                return pic;
            }
        }

        // ---------------- 字节 → 图像 ----------------

        /// <summary>把图像列表流的第一帧取成 HICON，并回填流实际消耗的字节数。</summary>
        private static IntPtr TakeIcon(byte[] data, int offset, int length, out int used)
        {
            used = 0;
            if (length <= 0) return IntPtr.Zero;

            byte[] chunk = new byte[length];
            Buffer.BlockCopy(data, offset, chunk, 0, length);

            IStream stream;
            CreateStreamOnHGlobal(IntPtr.Zero, true, out stream);
            try
            {
                stream.Write(chunk, chunk.Length, IntPtr.Zero);
                stream.Seek(0, 0, IntPtr.Zero);   // STREAM_SEEK_SET
                IntPtr himl = ImageList_Read(stream);
                if (himl == IntPtr.Zero) return IntPtr.Zero;
                try
                {
                    IntPtr hicon = ImageList_GetIcon(himl, 0, 0);
                    IntPtr pPos = Marshal.AllocHGlobal(8);
                    try
                    {
                        stream.Seek(0, 1, pPos);  // STREAM_SEEK_CUR
                        long pos = Marshal.ReadInt64(pPos);
                        used = (int)Math.Min(Math.Max(pos, 0L), (long)length);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(pPos);
                    }
                    return hicon;
                }
                finally
                {
                    ImageList_Destroy(himl);
                }
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        /// <summary>BMP 字节 → PNG 字节（WPF 解码，不依赖 System.Drawing）。</summary>
        public static byte[] BmpToPng(byte[] bmp, out int width, out int height)
        {
            width = height = 0;
            try
            {
                var decoder = new BmpBitmapDecoder(new MemoryStream(bmp),
                    BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapSource frame = decoder.Frames[0];
                width = frame.PixelWidth;
                height = frame.PixelHeight;
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(frame));
                using (var ms = new MemoryStream())
                {
                    encoder.Save(ms);
                    return ms.ToArray();
                }
            }
            catch
            {
                return null;
            }
        }

        public static byte[] IconToPng(IntPtr hicon, out int width, out int height)
        {
            width = height = 0;
            if (hicon == IntPtr.Zero) return null;
            try
            {
                BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(
                    hicon, new Int32Rect(0, 0, 0, 0), BitmapSizeOptions.FromEmptyOptions());
                if (src == null) return null;
                width = src.PixelWidth;
                height = src.PixelHeight;
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(src));
                using (var ms = new MemoryStream())
                {
                    encoder.Save(ms);
                    return ms.ToArray();
                }
            }
            catch
            {
                return null;
            }
            finally
            {
                DestroyIcon(hicon);
            }
        }

        /// <summary>PNG 字节 → WPF ImageSource（供 Window.Icon）。</summary>
        public static BitmapSource ToImageSource(byte[] png)
        {
            if (png == null || png.Length == 0) return null;
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = new MemoryStream(png);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch
            {
                return null;
            }
        }

        private sealed class ImageCacheEntry
        {
            public long Stamp;
            public BitmapSource Source;
        }

        // 图标/图片缓存：同一张 PNG/ICO 在重复开窗、标题栏图标、ImageButton/Image 控件里
        // 会反复被读盘解码。按 路径+修改时间 缓存已冻结的 BitmapSource，文件改了自动失效。
        private static readonly Dictionary<string, ImageCacheEntry> ImageCache =
            new Dictionary<string, ImageCacheEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly object ImageCacheGate = new object();

        private static BitmapSource LoadCached(string path, bool bestFrame)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string full;
            long stamp;
            try
            {
                full = File.Exists(path) ? Path.GetFullPath(path) : null;
                if (full == null) return null;
                var info = new FileInfo(full);
                stamp = info.LastWriteTimeUtc.Ticks ^ ((long)info.Length << 20);
            }
            catch { return null; }

            lock (ImageCacheGate)
            {
                ImageCacheEntry hit;
                if (ImageCache.TryGetValue(full, out hit) && hit.Stamp == stamp) return hit.Source;
            }

            try
            {
                var decoder = BitmapDecoder.Create(new MemoryStream(File.ReadAllBytes(full)),
                    BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                if (decoder.Frames.Count == 0) return null;
                BitmapSource frame = decoder.Frames[0];
                if (bestFrame)
                {
                    foreach (BitmapSource f in decoder.Frames)
                    {
                        if (f != null && (frame == null || f.PixelWidth > frame.PixelWidth)) frame = f;
                    }
                }
                if (frame == null || frame.PixelWidth <= 0 || frame.PixelHeight <= 0) return null;
                frame.Freeze();
                lock (ImageCacheGate)
                {
                    if (ImageCache.Count >= 128) ImageCache.Clear();
                    ImageCache[full] = new ImageCacheEntry { Stamp = stamp, Source = frame };
                }
                return frame;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>从磁盘读图像（ico/png/bmp，交给 WPF 解码器）：首帧，按路径缓存。</summary>
        public static BitmapSource LoadFile(string path)
        {
            return LoadCached(path, false);
        }

        /// <summary>从 ico 里取最大的一帧：按路径缓存。</summary>
        public static BitmapSource LoadIcoBest(string path)
        {
            return LoadCached(path, true);
        }
    }
}
