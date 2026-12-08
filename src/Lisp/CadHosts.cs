using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Microsoft.Win32;
using FreePress.Debugger.Core;

namespace FreePressIde.Lisp
{
    /// <summary>CAD 产品类型。三者 API 形状一致，但装配引用、进程名、COM ProgID 不同。</summary>
    public enum CadProductKind
    {
        AutoCAD = 0,
        GstarCAD = 1,
        ZWCAD = 2
    }

    /// <summary>一个已安装的 CAD（可执行文件 + COM 入口）。</summary>
    public sealed class CadProduct
    {
        public CadProductKind Kind;
        public string Name = string.Empty;
        public string Version = string.Empty;
        public string ExePath = string.Empty;
        public string ProgId = string.Empty;

        /// <summary>插件子目录名：cad\acad、cad\gstarcad、cad\zwcad。</summary>
        public string Flavor
        {
            get
            {
                switch (Kind)
                {
                    case CadProductKind.GstarCAD: return "gstarcad";
                    case CadProductKind.ZWCAD: return "zwcad";
                    default: return "acad";
                }
            }
        }

        public string DisplayName
        {
            get
            {
                return string.IsNullOrEmpty(Version) ? Name : (Name + " " + Version);
            }
        }

        /// <summary>版本号数值（24.3 → 24.3），用来排序；读不到时为 0。</summary>
        public double VersionValue
        {
            get
            {
                double value;
                if (double.TryParse(Version ?? string.Empty, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out value))
                {
                    return value;
                }
                return 0;
            }
        }

        /// <summary>
        /// 选择框里的补充说明（为空表示没有特别要注意的）。
        /// .NET Framework 4.8 的程序集在 AutoCAD 2025 上要 2025.1 及以上才恢复支持，
        /// 这里只提示，不拦人 —— 版本装了什么补丁，只有用户自己清楚。
        /// </summary>
        public string Note
        {
            get
            {
                if (Kind == CadProductKind.AutoCAD && VersionValue >= 25.0)
                {
                    return "需 2025.1 及以上（2025.1 恢复了 .NET Framework 4.8 插件支持）";
                }
                return string.Empty;
            }
        }

        /// <summary>下拉框里显示的文字。</summary>
        public string PickerText
        {
            get
            {
                return string.IsNullOrEmpty(Note) ? DisplayName : DisplayName + "   —   " + Note;
            }
        }

        public override string ToString()
        {
            return DisplayName + (string.IsNullOrEmpty(ExePath) ? string.Empty : "  —  " + ExePath);
        }
    }

    /// <summary>一个已经在跑的 CAD 进程（带/不带桥插件）。</summary>
    public sealed class CadHostInfo
    {
        public int ProcessId;
        public string Product = string.Empty;
        public string RootDirectory = string.Empty;
        public string Protocol = string.Empty;
        public DateTime LastSeenUtc;
        public string ExePath = string.Empty;
        public string WindowTitle = string.Empty;

        /// <summary>该进程里的桥插件是否是新版（协议号对得上）。</summary>
        public bool IsCurrentProtocol
        {
            get { return string.Equals(Protocol, LispBridge.ProtocolVersion, StringComparison.OrdinalIgnoreCase); }
        }

        public string DisplayName
        {
            get
            {
                string product = string.IsNullOrEmpty(Product) ? "CAD" : Product;
                string title = string.IsNullOrEmpty(WindowTitle) ? string.Empty : "  [" + WindowTitle + "]";
                return product + "  (pid " + ProcessId.ToString(CultureInfo.InvariantCulture) + ")" + title;
            }
        }

        public override string ToString()
        {
            return DisplayName;
        }
    }

    /// <summary>
    /// 一个正在跑的 CAD 进程。和 <see cref="CadHostInfo"/> 的区别：
    /// 这个只看"进程在不在"，不看有没有装插件 —— 用来给"使用已打开的实例"列清单。
    /// </summary>
    public sealed class RunningProcess
    {
        public int ProcessId;
        public string ProcessName = string.Empty;
        public string ExePath = string.Empty;
        public string Title = string.Empty;

        /// <summary>匹配到的已安装产品（认不出时为空）。</summary>
        public CadProduct Product;

        /// <summary>这个进程里已经有插件心跳时非空。</summary>
        public CadHostInfo Host;

        public string DisplayName
        {
            get
            {
                string product = Product != null ? Product.DisplayName : ProcessName;
                string title = string.IsNullOrEmpty(Title) ? string.Empty : "  [" + Title + "]";
                string bridged = Host == null ? "（未装插件）" : "（插件 " + Host.Protocol + "）";
                return product + "  pid " + ProcessId.ToString(CultureInfo.InvariantCulture) + bridged + title;
            }
        }

        public override string ToString()
        {
            return DisplayName;
        }
    }

    /// <summary>
    /// 找已安装的 CAD、找已经在跑的 CAD、把 IDE 的目标切到某一个实例。
    ///
    /// 为什么要"每一个进程一套目录"：桥是文件桥，请求目录是共享的。
    /// 同时开两个 CAD（比如 2020 和 2024）时，两个进程都在轮询同一个目录，
    /// 谁先空闲谁把请求领走 —— 用户点"加载到 2024"，结果装进了 2020。
    /// 所以插件启动时把自己的进程号写进目录名，IDE 只往选中实例的目录投递。
    /// </summary>
    public static class CadHosts
    {
        /// <summary>CAD 主进程名（小写）。</summary>
        private static readonly string[] ProcessNames = { "acad", "gcad", "gstarcad", "zwcad" };

        /// <summary>枚举已安装的 CAD（注册表优先，常见安装路径兜底）。按名称排序、去重。</summary>
        public static List<CadProduct> DiscoverInstalled()
        {
            var products = new List<CadProduct>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            AddAutoCadProducts(products, seen);
            AddOtherProduct(products, seen, CadProductKind.GstarCAD,
                new[] { @"SOFTWARE\Gstarsoft\GstarCAD", @"SOFTWARE\WOW6432Node\Gstarsoft\GstarCAD" },
                new[] { "gcad.exe", "gstarcad.exe" },
                "GstarCAD",
                new[] { @"Gstarsoft", @"GstarCAD" });
            AddOtherProduct(products, seen, CadProductKind.ZWCAD,
                new[] { @"SOFTWARE\ZWSOFT\ZWCAD", @"SOFTWARE\WOW6432Node\ZWSOFT\ZWCAD" },
                new[] { "ZWCAD.exe" },
                "ZWCAD",
                new[] { @"ZWSOFT" });

            // 新版本在前：默认目标应该是用户最可能用的那一版，而不是字符串排序里
            // 恰好靠前的 20.1（AutoCAD 2016）。
            products.Sort((a, b) =>
            {
                int byKind = a.Kind.CompareTo(b.Kind);
                if (byKind != 0)
                {
                    return byKind;
                }
                return b.VersionValue.CompareTo(a.VersionValue);
            });
            return products;
        }

        private static void AddAutoCadProducts(List<CadProduct> products, HashSet<string> seen)
        {
            RegistryHive[] hives = { RegistryHive.LocalMachine, RegistryHive.CurrentUser };
            string[] roots = { @"SOFTWARE\Autodesk\AutoCAD", @"SOFTWARE\WOW6432Node\Autodesk\AutoCAD" };

            for (int h = 0; h < hives.Length; h++)
            {
                for (int r = 0; r < roots.Length; r++)
                {
                    try
                    {
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hives[h], RegistryView.Registry64))
                        using (RegistryKey root = baseKey.OpenSubKey(roots[r]))
                        {
                            if (root == null)
                            {
                                continue;
                            }

                            foreach (string versionKey in root.GetSubKeyNames())
                            {
                                using (RegistryKey version = root.OpenSubKey(versionKey))
                                {
                                    if (version == null)
                                    {
                                        continue;
                                    }

                                    foreach (string productKey in version.GetSubKeyNames())
                                    {
                                        using (RegistryKey product = version.OpenSubKey(productKey))
                                        {
                                            if (product == null)
                                            {
                                                continue;
                                            }

                                            string location = product.GetValue("AcadLocation") as string;
                                            if (string.IsNullOrEmpty(location))
                                            {
                                                continue;
                                            }

                                            string exe = Path.Combine(location, "acad.exe");
                                            if (!File.Exists(exe) || !seen.Add(exe))
                                            {
                                                continue;
                                            }

                                            string productVersion = ReadMajorMinor(exe);
                                            products.Add(new CadProduct
                                            {
                                                Kind = CadProductKind.AutoCAD,
                                                Name = "AutoCAD",
                                                Version = productVersion,
                                                ExePath = exe,
                                                ProgId = string.IsNullOrEmpty(productVersion)
                                                    ? "AutoCAD.Application"
                                                    : "AutoCAD.Application." + productVersion
                                            });
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // 权限/结构不符时跳过这一支。
                    }
                }
            }
        }

        /// <summary>GstarCAD / ZWCAD：注册表里只取安装目录，拿不到就扫常见路径。</summary>
        private static void AddOtherProduct(List<CadProduct> products, HashSet<string> seen,
            CadProductKind kind, string[] registryRoots, string[] exeNames, string productName,
            string[] programDirs)
        {
            RegistryHive[] hives = { RegistryHive.LocalMachine, RegistryHive.CurrentUser };
            for (int h = 0; h < hives.Length; h++)
            {
                for (int r = 0; r < registryRoots.Length; r++)
                {
                    try
                    {
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hives[h], RegistryView.Registry64))
                        using (RegistryKey root = baseKey.OpenSubKey(registryRoots[r]))
                        {
                            if (root == null)
                            {
                                continue;
                            }

                            foreach (string versionKey in root.GetSubKeyNames())
                            {
                                using (RegistryKey version = root.OpenSubKey(versionKey))
                                {
                                    if (version == null)
                                    {
                                        continue;
                                    }

                                    string location = version.GetValue("InstallPath") as string
                                        ?? version.GetValue("InstallDir") as string
                                        ?? version.GetValue("Location") as string;
                                    TryAddFromDirectory(products, seen, kind, location, exeNames, productName);
                                }
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // 忽略。
                    }
                }
            }

            string[] programRoots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            };

            foreach (string programRoot in programRoots)
            {
                if (string.IsNullOrEmpty(programRoot) || !Directory.Exists(programRoot))
                {
                    continue;
                }

                foreach (string dirName in programDirs)
                {
                    foreach (string pattern in new[] { dirName + "*", "*" + dirName + "*" })
                    {
                        string[] dirs;
                        try
                        {
                            dirs = Directory.GetDirectories(programRoot, pattern);
                        }
                        catch (Exception)
                        {
                            continue;
                        }

                        foreach (string dir in dirs)
                        {
                            TryAddFromDirectory(products, seen, kind, dir, exeNames, productName);
                        }
                    }
                }
            }
        }

        private static void TryAddFromDirectory(List<CadProduct> products, HashSet<string> seen,
            CadProductKind kind, string directory, string[] exeNames, string productName)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return;
            }

            foreach (string exeName in exeNames)
            {
                string exe = Path.Combine(directory, exeName);
                if (!File.Exists(exe) || !seen.Add(exe))
                {
                    continue;
                }

                products.Add(new CadProduct
                {
                    Kind = kind,
                    Name = productName,
                    Version = ReadMajorMinor(exe),
                    ExePath = exe,
                    ProgId = kind == CadProductKind.GstarCAD ? "GstarCAD.Application" : "ZWCAD.Application"
                });
                return;
            }
        }

        /// <summary>可执行文件的主.次版本（AutoCAD 的 24.3 这种形式），读不到返回空。</summary>
        private static string ReadMajorMinor(string exePath)
        {
            try
            {
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(exePath);
                if (info.ProductMajorPart > 0)
                {
                    return info.ProductMajorPart.ToString(CultureInfo.InvariantCulture)
                        + "." + info.ProductMinorPart.ToString(CultureInfo.InvariantCulture);
                }
            }
            catch (Exception)
            {
                // 忽略。
            }
            return string.Empty;
        }

        /// <summary>枚举正在跑的 CAD 进程（含没装插件的），并尽量对上已安装产品与心跳。</summary>
        public static List<RunningProcess> DiscoverRunning()
        {
            var result = new List<RunningProcess>();
            List<CadProduct> installed = DiscoverInstalled();
            var hosts = new Dictionary<int, CadHostInfo>();
            foreach (CadHostInfo host in DiscoverHosts())
            {
                hosts[host.ProcessId] = host;
            }

            Process[] processes;
            try
            {
                processes = Process.GetProcesses();
            }
            catch (Exception)
            {
                return result;
            }

            foreach (Process process in processes)
            {
                string name;
                try
                {
                    name = (process.ProcessName ?? string.Empty).ToLowerInvariant();
                }
                catch (Exception)
                {
                    continue;
                }

                if (Array.IndexOf(ProcessNames, name) < 0)
                {
                    continue;
                }

                var item = new RunningProcess
                {
                    ProcessId = process.Id,
                    ProcessName = name
                };

                try
                {
                    item.ExePath = process.MainModule != null ? process.MainModule.FileName : string.Empty;
                    item.Title = process.MainWindowTitle;
                }
                catch (Exception)
                {
                    // 权限不足时只能拿到进程名。
                }

                if (!string.IsNullOrEmpty(item.ExePath))
                {
                    item.Product = installed.Find(p =>
                        string.Equals(p.ExePath, item.ExePath, StringComparison.OrdinalIgnoreCase));
                }

                CadHostInfo host;
                if (hosts.TryGetValue(process.Id, out host))
                {
                    item.Host = host;
                }

                result.Add(item);
                process.Dispose();
            }

            result.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        /// <summary>枚举所有开着、且已经装了本插件的 CAD 实例（心跳新鲜）。</summary>
        public static List<CadHostInfo> DiscoverHosts()
        {
            var hosts = new List<CadHostInfo>();

            try
            {
                if (Directory.Exists(LispBridge.HostsRoot))
                {
                    foreach (string dir in Directory.GetDirectories(LispBridge.HostsRoot, "p*"))
                    {
                        LispBridgeHeartbeat beat = LispBridge.ReadHeartbeat(dir);
                        if (!beat.Found || !beat.IsFresh)
                        {
                            continue;
                        }

                        hosts.Add(BuildHost(beat, dir));
                    }
                }
            }
            catch (Exception)
            {
                // 目录不可读时按没有实例处理。
            }

            // 旧版插件直接写在共享目录：也认，省得用户升级后一脸问号。
            LispBridgeHeartbeat legacy = LispBridge.ReadHeartbeat(LispBridge.LegacyRoot);
            if (legacy.Found && legacy.IsFresh)
            {
                CadHostInfo host = BuildHost(legacy, LispBridge.LegacyRoot);
                if (hosts.Find(h => h.ProcessId == host.ProcessId) == null)
                {
                    hosts.Add(host);
                }
            }

            hosts.Sort((a, b) => a.ProcessId.CompareTo(b.ProcessId));
            return hosts;
        }

        private static CadHostInfo BuildHost(LispBridgeHeartbeat beat, string rootDirectory)
        {
            var host = new CadHostInfo
            {
                ProcessId = beat.ProcessId,
                Product = beat.Product ?? string.Empty,
                Protocol = beat.Version ?? string.Empty,
                RootDirectory = rootDirectory,
                LastSeenUtc = beat.TimestampUtc
            };

            try
            {
                Process process = Process.GetProcessById(beat.ProcessId);
                host.ExePath = process.MainModule != null ? process.MainModule.FileName : string.Empty;
                host.WindowTitle = process.MainWindowTitle;
                if (string.IsNullOrEmpty(host.Product))
                {
                    host.Product = process.ProcessName;
                }
            }
            catch (Exception)
            {
                // 进程刚退出：保留心跳里的信息即可。
            }

            return host;
        }

        /// <summary>把 IDE 的投递目标切到这个实例。之后所有桥调用都只发给它。</summary>
        public static void Use(CadHostInfo host)
        {
            if (host == null)
            {
                LispBridge.HostProcessId = 0;
                return;
            }
            LispBridge.HostProcessId = host.ProcessId;
        }

        public static void Detach()
        {
            LispBridge.HostProcessId = 0;
        }

        /// <summary>当前目标实例（没有则返回 null）。</summary>
        public static CadHostInfo Current()
        {
            int pid = LispBridge.HostProcessId;
            if (pid <= 0)
            {
                return null;
            }

            foreach (CadHostInfo host in DiscoverHosts())
            {
                if (host.ProcessId == pid)
                {
                    return host;
                }
            }
            return null;
        }

        // ---------------- 启动 / 定位可执行文件 ----------------

        /// <summary>
        /// 被 Autodesk 停用、不允许再启动的版本：20.1 = AutoCAD 2016。
        /// 只做识别（显示、日志里能说明"为什么跳过"），绝不启动。
        /// </summary>
        public static bool IsRetired(CadProduct product)
        {
            return product != null
                && product.Kind == CadProductKind.AutoCAD
                && product.VersionValue >= 20.05
                && product.VersionValue < 20.15;
        }

        /// <summary>
        /// 挑一个可以启动的 AutoCAD 可执行文件（最高版本优先，跳过已停用版本）。
        /// hint 为用户指定路径，命中且可用时优先。
        /// </summary>
        public static string PickAutoCadExe(string hint = null)
        {
            CadProduct product = PickAutoCad(hint);
            return product == null ? string.Empty : product.ExePath;
        }

        public static CadProduct PickAutoCad(string hint = null)
        {
            if (!string.IsNullOrEmpty(hint))
            {
                try
                {
                    if (System.IO.File.Exists(hint))
                    {
                        FileVersionInfo info = FileVersionInfo.GetVersionInfo(hint);
                        CadProduct hinted = new CadProduct
                        {
                            Kind = CadProductKind.AutoCAD,
                            Name = "AutoCAD",
                            Version = info.ProductMajorPart > 0
                                ? info.ProductMajorPart + "." + info.ProductMinorPart
                                : string.Empty,
                            ExePath = hint
                        };
                        if (!IsRetired(hinted))
                        {
                            return hinted;
                        }
                    }
                }
                catch (Exception)
                {
                    // hint 读不动就继续往下挑。
                }
            }

            CadProduct best = null;
            foreach (CadProduct product in DiscoverInstalled())
            {
                if (product.Kind != CadProductKind.AutoCAD || IsRetired(product))
                {
                    continue;
                }
                if (string.IsNullOrEmpty(product.ExePath) || !System.IO.File.Exists(product.ExePath))
                {
                    continue;
                }
                if (best == null || product.VersionValue > best.VersionValue)
                {
                    best = product;
                }
            }
            return best;
        }
    }
}
