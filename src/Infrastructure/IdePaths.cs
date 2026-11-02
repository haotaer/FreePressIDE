using System;
using System.IO;

namespace FreePressIde
{
    /// <summary>
    /// 所有"运行时产物"（日志、离屏截图、临时工程、语法导出…）的落点。
    ///
    /// 以前这些路径是写死的 <c>D:\FreePress\xxx.log</c> —— 于是仓库根目录会被
    /// autoshot.png / ide_selftest.log / dcl_shot.png / windowshot.log 这类文件塞满，
    /// 既污染源码目录，也容易被误提交。现在统一收到用户目录：
    ///
    ///   %LOCALAPPDATA%\FreePressIde\logs   日志
    ///   %LOCALAPPDATA%\FreePressIde\shots  截图
    ///   %LOCALAPPDATA%\FreePressIde\temp   临时工程/导出
    ///
    /// 需要换位置（比如放到内存盘上跑回归）时设环境变量 FREEPRESS_IDE_DATA 即可。
    /// 菜单「工具 &gt; 打开日志目录」直接打开这里。
    /// </summary>
    internal static class IdePaths
    {
        private static string _root;

        /// <summary>数据根目录。可用 FREEPRESS_IDE_DATA 覆盖。</summary>
        public static string DataRoot
        {
            get
            {
                if (_root != null)
                {
                    return _root;
                }
                string custom = Environment.GetEnvironmentVariable("FREEPRESS_IDE_DATA");
                if (!string.IsNullOrWhiteSpace(custom))
                {
                    _root = custom;
                }
                else
                {
                    string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    _root = string.IsNullOrEmpty(local)
                        ? Path.Combine(Path.GetTempPath(), "FreePressIde")
                        : Path.Combine(local, "FreePressIde");
                }
                Ensure(_root);
                return _root;
            }
        }

        public static string LogDir { get { return Ensure(Path.Combine(DataRoot, "logs")); } }

        public static string ShotDir { get { return Ensure(Path.Combine(DataRoot, "shots")); } }

        public static string TempDir { get { return Ensure(Path.Combine(DataRoot, "temp")); } }

        /// <summary>日志文件绝对路径（目录自动建好）。</summary>
        public static string Log(string fileName)
        {
            return Path.Combine(LogDir, Safe(fileName));
        }

        /// <summary>截图文件绝对路径（目录自动建好）。</summary>
        public static string Shot(string fileName)
        {
            return Path.Combine(ShotDir, Safe(fileName));
        }

        /// <summary>临时文件/临时工程路径（目录自动建好）。</summary>
        public static string Temp(string name)
        {
            return Path.Combine(TempDir, Safe(name));
        }

        private static string Safe(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "output";
            }
            foreach (char bad in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(bad, '_');
            }
            return name;
        }

        private static string Ensure(string dir)
        {
            try
            {
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
            }
            catch
            {
                // 目录建不出来（权限/只读盘）时退回系统临时目录，保证功能不至于整块失败
                try
                {
                    string fallback = Path.Combine(Path.GetTempPath(), "FreePressIde");
                    Directory.CreateDirectory(fallback);
                    return fallback;
                }
                catch
                {
                }
            }
            return dir;
        }
    }
}
