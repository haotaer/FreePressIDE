using System;
using System.IO;
using System.Text;

namespace FreePressIde.Project
{
    /// <summary>
    /// 路径归一化。打开工程/文件、命令行参数、拖放进来的路径都会先过这里，
    /// 避免 "D:\FreePress\" / "D:/FreePress" / "\"D:\FreePress\"" 被当成不同路径，
    /// 也避免把根目录 "D:\" 当成合法目标（旧版就是在这种半截路径上报"文件不存在: D:\"）。
    /// </summary>
    public static class PathUtil
    {
        /// <summary>
        /// 归一化：去首尾空白与成对引号 → 转绝对路径 → 去掉末尾多余分隔符（根目录保留 "D:\"）。
        /// 失败时返回原值（调用方自己再判断存在性）。
        /// </summary>
        public static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }
            string value = path.Trim().Trim('"').Trim('\'');
            if (value.Length == 0)
            {
                return string.Empty;
            }
            try
            {
                value = Path.GetFullPath(value);
            }
            catch
            {
                return value;
            }
            // "D:\" 保持原样；其它去掉尾部 \ 或 /
            if (value.Length > 3)
            {
                value = value.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            return value;
        }

        /// <summary>是否只是盘符根目录（"D:\" / "/"）——这类路径不能当工程打开。</summary>
        public static bool IsDriveRoot(string path)
        {
            string p = Normalize(path);
            if (p.Length == 0)
            {
                return false;
            }
            string root = Path.GetPathRoot(p) ?? string.Empty;
            return p.Length <= root.Length + 1 && p.Length <= 3;
        }

        /// <summary>给用户看的错误描述：区分"找不到"和"路径不完整"。</summary>
        public static string DescribeMissing(string path)
        {
            string p = Normalize(path);
            if (p.Length == 0)
            {
                return "路径为空。";
            }
            if (IsDriveRoot(p))
            {
                return "路径不完整：" + p + "\n这只是一个盘符根目录，请选择具体的工程文件或工程文件夹。";
            }
            if (Directory.Exists(p))
            {
                return "目录存在但无法作为工程打开：" + p;
            }
            return "路径不存在：" + p;
        }

        /// <summary>取"看起来像工程"的短名（状态栏/标题用），空路径返回空串。</summary>
        public static string ShortName(string path)
        {
            string p = Normalize(path);
            if (p.Length == 0)
            {
                return string.Empty;
            }
            if (IsDriveRoot(p))
            {
                return p;
            }
            try
            {
                string name = Path.GetFileName(p);
                return string.IsNullOrEmpty(name) ? p : name;
            }
            catch
            {
                return p;
            }
        }

        /// <summary>把路径按当前平台分隔符统一（比较/拼 key 前用）。</summary>
        public static string Canonical(string path)
        {
            string p = Normalize(path);
            return p.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        }
    }
}
