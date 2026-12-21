using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Media;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// 读取宿主 FreePress 的共享主题（D:\FreePressProjects\C#net4.8FreePresstools\src\Shared\Theme\ThemeManager）。
    ///
    /// 优先反射调用已加载的 FreePress.Theme.ThemeManager（拿到运行时正在用的主题参数），
    /// 拿不到就退化为直接读 &lt;FreePress根&gt;\user\FreePress.ini 的 SkinTheme，
    /// 再读 &lt;FreePress根&gt;\Theme\&lt;主题&gt;.theme 的 key=value 文本。
    /// 这样 FreeFdclRuntime 不需要编译依赖 HandyControl / 主题引擎，也不会出现第二份配色算法。
    /// </summary>
    internal static class FdclSharedTheme
    {
        private static FdclTheme _cache;
        private static DateTime _cacheAt = DateTime.MinValue;
        private static string _cacheKey;
        private static readonly TimeSpan CacheLife = TimeSpan.FromSeconds(2);

        /// <summary>当前共享主题名（诊断用）。</summary>
        public static string CurrentName
        {
            get
            {
                FdclTheme t = Get();
                return t == null ? "(none)" : t.Name;
            }
        }

        public static FdclTheme Get()
        {
            DateTime now = DateTime.UtcNow;
            // 缓存窗口内直接返回：StampedKey 每次都要拼路径 + File.GetLastWriteTimeUtc，
            // 每次开窗都探一次磁盘属于白花时间。过期后再探测 ini 变更，键没变就继续复用旧实例
            // （实例复用也保住了它内部已解析的样式表和画刷缓存）。
            if (_cache != null && now - _cacheAt < CacheLife) return _cache;
            string key = StampedKey();
            if (_cache != null && _cacheKey == key)
            {
                _cacheAt = now;
                return _cache;
            }
            // 先读 .theme 文件（ini 是唯一入口，文件就是当前生效的主题）；
            // 文件不存在（主题只在引擎里有，如内置/扩展主题）才问共享引擎。
            FdclTheme theme = Build(FromThemeFile() ?? FromManagerReflection());
            _cache = theme;
            _cacheKey = key;
            _cacheAt = now;
            return theme;
        }

        /// <summary>按名字取共享主题（"深色"/"浅色"/dark/light…），没有就返回 null。</summary>
        public static FdclTheme TryNamed(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string n = name.Trim();
            if (n.Equals("dark", StringComparison.OrdinalIgnoreCase)) n = "深色";
            if (n.Equals("light", StringComparison.OrdinalIgnoreCase)) n = "浅色";

            DateTime now = DateTime.UtcNow;
            lock (_namedGate)
            {
                if (now - _namedAt < NamedCacheLife)
                {
                    FdclTheme cached;
                    if (_namedCache.TryGetValue(n, out cached)) return cached;
                }
            }

            FdclTheme found = null;
            try
            {
                string root = FindRoot();
                if (!string.IsNullOrEmpty(root))
                {
                    string file = Path.Combine(root, "Theme", n + ".theme");
                    if (File.Exists(file)) found = Build(ReadThemeFile(file, n));
                    if (found == null)
                    {
                        string iniName = ReadIniTheme(root);
                        if (string.Equals(iniName, n, StringComparison.OrdinalIgnoreCase)) found = Get();
                    }
                }
            }
            catch { }

            if (found != null)
            {
                lock (_namedGate)
                {
                    if (now - _namedAt >= NamedCacheLife)
                    {
                        _namedCache.Clear();
                        _namedAt = now;
                    }
                    _namedCache[n] = found;
                }
            }
            return found;
        }

        private static readonly Dictionary<string, FdclTheme> _namedCache =
            new Dictionary<string, FdclTheme>(StringComparer.OrdinalIgnoreCase);
        private static readonly object _namedGate = new object();
        private static DateTime _namedAt = DateTime.MinValue;
        private static readonly TimeSpan NamedCacheLife = TimeSpan.FromSeconds(5);

        public static void Invalidate()
        {
            _cache = null;
            _cacheKey = null;
            _cacheAt = DateTime.MinValue;
            lock (_namedGate)
            {
                _namedCache.Clear();
                _namedAt = DateTime.MinValue;
            }
        }

        /// <summary>诊断：当前从哪个根目录、哪个 ini、哪个主题文件取色。</summary>
        internal static string Describe()
        {
            try
            {
                string root = FindRoot();
                if (string.IsNullOrEmpty(root)) return "root=(not found)";
                string ini = Path.Combine(root, "user", "FreePress.ini");
                string name = ReadIniTheme(root);
                string file = Path.Combine(root, "Theme", name + ".theme");
                return "root=" + root + " ini=" + (File.Exists(ini) ? "yes" : "no")
                       + " name=" + name + " theme=" + (File.Exists(file) ? "yes" : "no");
            }
            catch (Exception ex)
            {
                return "describe failed: " + ex.Message;
            }
        }
        private static string StampedKey()
        {
            string ini = Path.Combine(FindRoot() ?? string.Empty, "user", "FreePress.ini");
            if (File.Exists(ini))
            {
                try { return File.GetLastWriteTimeUtc(ini).Ticks.ToString(CultureInfo.InvariantCulture); }
                catch { }
            }
            return "0";
        }

        private static FdclTheme Build(Params p)
        {
            if (p == null) return FdclTheme.CreateLight();

            var theme = new FdclTheme
            {
                Name = "Shared:" + p.Name,
                // ODCL 的坐标是按 DIP 排的，字体保持原版 MS Shell Dlg/10 才不会错位
                FontFamily = "MS Shell Dlg",
                FontSize = 10,
                Background = p.Background,
                Surface = p.Surface,
                Foreground = p.Foreground,
                MutedForeground = p.Muted,
                Border = p.Border,
                Accent = p.Accent,
                AccentHover = Lighten(p.Accent, p.Dark ? 0.18 : -0.12),
                Radius = p.Radius,
                ControlHeight = 24
            };

            // 按钮：主题没给按钮色时用"表面色 + 文字色"，避免整片强调色块压满界面
            theme.ButtonFill = p.ButtonFill;
            theme.ButtonText = ContrastText(p.ButtonFill);
            theme.ButtonBorderThickness = 1;
            theme.AccentHover = Lighten(p.ButtonFill, p.Dark ? 0.12 : -0.06);
            return theme;
        }

        // ---------------- 反射走共享引擎 ----------------

        private sealed class Params
        {
            public string Name = "Light";
            public bool Dark;
            public Color Background = Colors.White;
            public Color Surface = Colors.White;
            public Color Foreground = Colors.Black;
            public Color Muted = Colors.Gray;
            public Color Border = Colors.Gray;
            public Color Accent = Color.FromRgb(0x00, 0x78, 0xD4);
            public Color ButtonFill = Colors.White;
            public double Radius = 4;
        }

        private static Params FromManagerReflection()
        {
            try
            {
                Type tm = FindType("FreePress.Theme.ThemeManager");
                if (tm == null) return null;

                // 主题名以 ini 为准（ini 是唯一入口），参数交给共享引擎解析；
                // 引擎自己的 ini 路径可能不在 FreePress 根（如插件跑在别的进程），不能反着来。
                string name = ReadIniTheme(FindRoot());
                MethodInfo loadTheme = tm.GetMethod("LoadTheme", BindingFlags.Public | BindingFlags.Static);
                if (string.IsNullOrEmpty(name) && loadTheme != null && loadTheme.GetParameters().Length >= 2)
                {
                    object[] args = { "ThemeManager", "SkinTheme", "深色" };
                    name = loadTheme.Invoke(null, args) as string;
                }

                MethodInfo loadParams = tm.GetMethod("LoadThemeParamsCached", BindingFlags.Public | BindingFlags.Static)
                                        ?? tm.GetMethod("LoadThemeParams", BindingFlags.Public | BindingFlags.Static);
                if (loadParams == null) return null;
                if (string.IsNullOrEmpty(name)) name = "深色";
                object p;
                try { p = loadParams.Invoke(null, new object[] { name }); }
                catch { p = null; }
                if (p == null) return null;

                var result = new Params { Name = name };
                result.Background = ReadColor(p, "BackgroundColor") ?? Colors.White;
                result.Foreground = ReadColor(p, "TextColor") ?? ReadColor(p, "ForegroundColor") ?? Colors.Black;
                result.Surface = ReadColor(p, "CardColor") ?? Blend(result.Background, result.Foreground, 0.06);
                result.Muted = ReadColor(p, "DisabledColor") ?? Blend(result.Foreground, result.Background, 0.45);
                result.Border = ReadColor(p, "BorderColor") ?? Blend(result.Foreground, result.Background, 0.72);
                result.Accent = ReadColor(p, "AccentColor") ?? Color.FromRgb(0x00, 0x78, 0xD4);
                result.ButtonFill = result.Surface;
                result.Radius = ReadDouble(p, "CornerRadius") ?? 4;
                result.Dark = Luminance(result.Background) < 0.5;
                string skin = ReadString(p, "SkinType");
                if (!string.IsNullOrEmpty(skin) && skin.IndexOf("dark", StringComparison.OrdinalIgnoreCase) >= 0) result.Dark = true;
                return result;
            }
            catch
            {
                return null;
            }
        }

        internal static Type FindType(string fullName)
        {
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t;
                try { t = asm.GetType(fullName, false); }
                catch { continue; }
                if (t != null) return t;
            }
            // 宿主程序集可能还没被加载/类型在当前程序集里
            foreach (string file in Directory.GetFiles(AppDomain.CurrentDomain.BaseDirectory, "FreePress*.dll"))
            {
                try
                {
                    Type t = Assembly.LoadFrom(file).GetType(fullName, false);
                    if (t != null) return t;
                }
                catch { }
            }
            return null;
        }

        private static Color? ReadColor(object target, string prop)
        {
            try
            {
                PropertyInfo pi = target.GetType().GetProperty(prop, BindingFlags.Public | BindingFlags.Instance);
                if (pi == null) return null;
                object v = pi.GetValue(target, null);
                if (v is Color) return (Color)v;
                return null;
            }
            catch { return null; }
        }

        private static double? ReadDouble(object target, string prop)
        {
            try
            {
                PropertyInfo pi = target.GetType().GetProperty(prop, BindingFlags.Public | BindingFlags.Instance);
                if (pi == null) return null;
                object v = pi.GetValue(target, null);
                if (v is double) return (double)v;
                return null;
            }
            catch { return null; }
        }

        private static string ReadString(object target, string prop)
        {
            try
            {
                PropertyInfo pi = target.GetType().GetProperty(prop, BindingFlags.Public | BindingFlags.Instance);
                return pi == null ? null : Convert.ToString(pi.GetValue(target, null), CultureInfo.InvariantCulture);
            }
            catch { return null; }
        }

        // ---------------- 文件兜底 ----------------

        private static Params FromThemeFile()
        {
            try
            {
                string root = FindRoot();
                if (string.IsNullOrEmpty(root)) return null;
                string name = ReadIniTheme(root);
                string file = Path.Combine(root, "Theme", name + ".theme");
                if (!File.Exists(file)) file = Path.Combine(root, "Theme", "深色.theme");
                if (!File.Exists(file)) return null;
                return ReadThemeFile(file, name);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>解析 &lt;FreePress&gt;\Theme\&lt;名&gt;.theme（纯 key=value 文本）。</summary>
        private static Params ReadThemeFile(string file, string name)
        {
            try
            {
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in File.ReadAllLines(file, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal) || line.StartsWith(";", StringComparison.Ordinal)) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    map[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }

                var p = new Params { Name = name };
                p.Background = ParseColor(Get(map, "BackgroundColor")) ?? Colors.White;
                p.Foreground = ParseColor(Get(map, "TextColor")) ?? ParseColor(Get(map, "ForegroundColor")) ?? Colors.Black;
                p.Surface = ParseColor(Get(map, "CardColor")) ?? Blend(p.Background, p.Foreground, 0.06);
                p.Muted = ParseColor(Get(map, "DisabledColor")) ?? Blend(p.Foreground, p.Background, 0.45);
                p.Border = ParseColor(Get(map, "BorderColor")) ?? Blend(p.Foreground, p.Background, 0.72);
                p.Accent = ParseColor(Get(map, "AccentColor")) ?? Color.FromRgb(0x00, 0x78, 0xD4);
                double radius;
                p.Radius = double.TryParse(Get(map, "CornerRadius"), NumberStyles.Float, CultureInfo.InvariantCulture, out radius) ? radius : 4;
                p.Dark = Luminance(p.Background) < 0.5;
                string skin = Get(map, "SkinType");
                if (!string.IsNullOrEmpty(skin) && skin.IndexOf("dark", StringComparison.OrdinalIgnoreCase) >= 0) p.Dark = true;
                p.ButtonFill = p.Surface;
                return p;
            }
            catch
            {
                return null;
            }
        }

        private static string Get(Dictionary<string, string> map, string key)
        {
            string v;
            return map.TryGetValue(key, out v) ? v : null;
        }

        private static string ReadIniTheme(string root)
        {
            string ini = Path.Combine(root, "user", "FreePress.ini");
            if (!File.Exists(ini)) return "深色";
            string section = string.Empty;
            try
            {
                // ini 是 UTF-8（带 BOM），且段头常写成 "[ThemeManager]   ;主题" —— 行内注释必须先截掉
                foreach (string raw in File.ReadAllLines(ini, Encoding.UTF8))
                {
                    string line = raw.Trim().TrimStart('\uFEFF').Trim();
                    if (line.Length == 0 || line.StartsWith(";", StringComparison.Ordinal) || line.StartsWith("#", StringComparison.Ordinal)) continue;
                    if (line.StartsWith("[", StringComparison.Ordinal))
                    {
                        string header = line.Substring(1);
                        int close = header.IndexOf(']');
                        if (close >= 0) header = header.Substring(0, close);
                        int comment = header.IndexOf(';');
                        if (comment >= 0) header = header.Substring(0, comment);
                        section = header.Trim();
                        continue;
                    }
                    if (!string.Equals(section, "ThemeManager", StringComparison.OrdinalIgnoreCase)) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    if (!line.Substring(0, eq).Trim().Equals("SkinTheme", StringComparison.OrdinalIgnoreCase)) continue;
                    string value = line.Substring(eq + 1).Trim();
                    int semi = value.IndexOf(';');
                    if (semi >= 0) value = value.Substring(0, semi).Trim();
                    if (value.Length > 0) return value;
                }
            }
            catch { }
            return "深色";
        }

        /// <summary>找 FreePress 根：DLL 所在目录往上找带 Theme 目录的那一级。</summary>
        public static string FindRoot()
        {
            try
            {
                string dir = Path.GetDirectoryName(typeof(FdclSharedTheme).Assembly.Location);
                for (int i = 0; i < 4 && !string.IsNullOrEmpty(dir); i++)
                {
                    if (Directory.Exists(Path.Combine(dir, "Theme"))) return dir;
                    dir = Path.GetDirectoryName(dir);
                }
            }
            catch { }

            foreach (string candidate in new[]
            {
                @"D:\FreePress",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FreePress")
            })
            {
                if (Directory.Exists(Path.Combine(candidate, "Theme"))) return candidate;
            }
            return null;
        }

        // ---------------- 颜色工具 ----------------

        private static Color? ParseColor(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string s = text.Trim().TrimStart('#');
            if (s.Length != 6 && s.Length != 8) return null;
            int r, g, b;
            if (!int.TryParse(s.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)) return null;
            if (!int.TryParse(s.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)) return null;
            if (!int.TryParse(s.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b)) return null;
            return Color.FromRgb((byte)r, (byte)g, (byte)b);
        }

        public static double Luminance(Color c)
        {
            return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
        }

        /// <summary>在黑/白里挑与底色对比度更高的文字色。</summary>
        public static Color ContrastText(Color background)
        {
            double l = Luminance(background);
            double withWhite = (1.05) / (l + 0.05);
            double withBlack = (l + 0.05) / 0.05;
            return withBlack >= withWhite ? Colors.Black : Colors.White;
        }

        public static Color Lighten(Color c, double amount)
        {
            Func<byte, byte> f = v =>
            {
                double d = v + (amount > 0 ? (255 - v) * amount : v * amount);
                return (byte)Math.Max(0, Math.Min(255, (int)Math.Round(d)));
            };
            return Color.FromRgb(f(c.R), f(c.G), f(c.B));
        }

        public static Color Blend(Color a, Color b, double ratioOfB)
        {
            double r = Math.Max(0, Math.Min(1, ratioOfB));
            return Color.FromRgb(
                (byte)Math.Round(a.R * (1 - r) + b.R * r),
                (byte)Math.Round(a.G * (1 - r) + b.G * r),
                (byte)Math.Round(a.B * (1 - r) + b.B * r));
        }
    }
}
