using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace FreePress.Debugger.Core
{
    /// <summary>
    /// 查找并启动 CAD。独立编辑器模式下不需要先手动打开 CAD：
    /// 可直接定位注册表里登记的 CAD 可执行文件，并把当前 .lsp 作为参数打开。
    ///
    /// 三家 CAD 的差异全部集中在 <see cref="CadPlatform"/>：进程名、exe 名、
    /// 注册表根键、安装目录、ProgID。本类只按这些描述去查，不再写死 acad.exe。
    /// </summary>
    public static class CadLauncher
    {
        /// <summary>CAD 是否已在运行（按进程名判断，不含本进程）。</summary>
        public static bool IsCadRunning()
        {
            return FindRunningProcess() != null;
        }

        /// <summary>已连接的 CAD 主窗口标题（未运行时为空）。</summary>
        public static string RunningCadTitle()
        {
            Process[] processes = FindRunningProcesses();
            for (int i = 0; i < processes.Length; i++)
            {
                try
                {
                    if (processes[i].MainWindowHandle != IntPtr.Zero
                        && !string.IsNullOrEmpty(processes[i].MainWindowTitle))
                    {
                        return processes[i].MainWindowTitle;
                    }
                }
                catch (Exception)
                {
                    // 忽略：只用于状态显示。
                }
            }
            return string.Empty;
        }

        /// <summary>正在运行的一个 CAD 进程（没有则返回 null）。</summary>
        public static Process FindRunningProcess()
        {
            Process[] processes = FindRunningProcesses();
            if (processes.Length == 0)
            {
                return null;
            }

            // 多个实例时优先挑有主窗口的那个，和 RunningCadTitle 的取法保持一致。
            for (int i = 0; i < processes.Length; i++)
            {
                try
                {
                    if (processes[i].MainWindowHandle != IntPtr.Zero)
                    {
                        return processes[i];
                    }
                }
                catch (Exception)
                {
                    // 已退出的进程句柄会抛异常，跳过即可。
                }
            }
            return processes[0];
        }

        /// <summary>按平台进程名列出正在运行的 CAD 进程。</summary>
        public static Process[] FindRunningProcesses()
        {
            string[] names = CadPlatform.ProcessNames;
            var result = new System.Collections.Generic.List<Process>();
            var seen = new System.Collections.Generic.HashSet<int>();

            for (int i = 0; i < names.Length; i++)
            {
                Process[] found;
                try
                {
                    found = Process.GetProcessesByName(names[i]);
                }
                catch (Exception)
                {
                    continue;
                }

                for (int j = 0; j < found.Length; j++)
                {
                    try
                    {
                        if (seen.Add(found[j].Id))
                        {
                            result.Add(found[j]);
                        }
                    }
                    catch (Exception)
                    {
                        // 忽略已退出进程。
                    }
                }
            }
            return result.ToArray();
        }

        /// <summary>定位 CAD 可执行文件。hint 为用户在设置里指定的路径。</summary>
        public static string FindCadExecutable(string hint)
        {
            if (!string.IsNullOrEmpty(hint) && File.Exists(hint))
            {
                return hint;
            }

            string fromRegistry = FindFromRegistry();
            if (!string.IsNullOrEmpty(fromRegistry))
            {
                return fromRegistry;
            }

            string fromPath = FindFromEnvironment();
            if (!string.IsNullOrEmpty(fromPath))
            {
                return fromPath;
            }

            // 最后一道：CAD 已经在跑，就按它的进程文件路径反推。
            string fromProcess = FindFromRunningProcess();
            if (!string.IsNullOrEmpty(fromProcess))
            {
                return fromProcess;
            }

            return FindFromCommonPaths();
        }

        /// <summary>PATH 里能不能直接找到这个 exe（不少 OEM 版会把安装目录加进 PATH）。</summary>
        private static string FindFromEnvironment()
        {
            string[] exeNames = CadPlatform.ExeNames;
            string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            string[] segments = path.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < exeNames.Length; i++)
            {
                for (int j = 0; j < segments.Length; j++)
                {
                    try
                    {
                        string candidate = Path.Combine(segments[j].Trim(), exeNames[i]);
                        if (File.Exists(candidate))
                        {
                            return candidate;
                        }
                    }
                    catch (Exception)
                    {
                        // 非法路径片段跳过。
                    }
                }
            }
            return string.Empty;
        }

        private static string FindFromRunningProcess()
        {
            Process process = FindRunningProcess();
            if (process == null)
            {
                return string.Empty;
            }
            try
            {
                return process.MainModule == null ? string.Empty : (process.MainModule.FileName ?? string.Empty);
            }
            catch (Exception)
            {
                // 权限不足读不到模块信息时放弃。
                return string.Empty;
            }
        }

        private static string FindFromRegistry()
        {
            string[] roots = CadPlatform.RegistryRoots;

            RegistryHive[] hives = new RegistryHive[]
            {
                RegistryHive.LocalMachine,
                RegistryHive.CurrentUser
            };

            for (int h = 0; h < hives.Length; h++)
            {
                for (int r = 0; r < roots.Length; r++)
                {
                    string found = ScanProductKey(hives[h], roots[r]);
                    if (!string.IsNullOrEmpty(found))
                    {
                        return found;
                    }
                }
            }
            return string.Empty;
        }

        /// <summary>
        /// 扫产品根键。三家的层级深浅不一样，统一递归往下找：
        ///   AutoCAD：根\R24.3\ACAD-8101:804 → AcadLocation
        ///   中望   ：根\ZWCADM\2026\zh-CN    → Location
        ///   浩辰   ：根\GstarCAD\2024        → InstallPath
        /// 判断依据只有一条：那个目录下真的存在对应 exe。
        /// </summary>
        private static string ScanProductKey(RegistryHive hive, string subKey)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                using (RegistryKey root = baseKey.OpenSubKey(subKey))
                {
                    if (root == null)
                    {
                        return string.Empty;
                    }

                    // 版本键可能很多（含历史版本），给个访问上限，别在注册表里转太久。
                    int budget = 400;
                    return ScanKeyForExe(root, 4, ref budget);
                }
            }
            catch (Exception)
            {
                // 权限不足或键不存在时忽略。
            }
            return string.Empty;
        }

        /// <summary>在键及其子键里找"安装目录下存在本平台 exe"的那一项，新的版本优先。</summary>
        private static string ScanKeyForExe(RegistryKey key, int depth, ref int budget)
        {
            if (budget-- <= 0)
            {
                return string.Empty;
            }

            string exe = MatchExe(ReadInstallLocation(key));
            if (!string.IsNullOrEmpty(exe))
            {
                return exe;
            }

            if (depth <= 0)
            {
                return string.Empty;
            }

            string[] names;
            try
            {
                names = key.GetSubKeyNames();
            }
            catch (Exception)
            {
                return string.Empty;
            }

            Array.Sort(names, StringComparer.OrdinalIgnoreCase);
            for (int i = names.Length - 1; i >= 0; i--)
            {
                try
                {
                    using (RegistryKey child = key.OpenSubKey(names[i]))
                    {
                        if (child == null)
                        {
                            continue;
                        }

                        string found = ScanKeyForExe(child, depth - 1, ref budget);
                        if (!string.IsNullOrEmpty(found))
                        {
                            return found;
                        }
                    }
                }
                catch (Exception)
                {
                    // 单个子键读不了就跳过。
                }
            }
            return string.Empty;
        }

        /// <summary>从注册表键里取安装目录，AutoCAD 叫 AcadLocation，中望/浩辰叫 InstallPath 一族。</summary>
        private static string ReadInstallLocation(RegistryKey key)
        {
            string[] valueNames = { "AcadLocation", "InstallPath", "InstallDir", "Location", "AppPath" };
            for (int i = 0; i < valueNames.Length; i++)
            {
                try
                {
                    string directory = key.GetValue(valueNames[i]) as string;
                    if (!string.IsNullOrEmpty(directory))
                    {
                        return directory;
                    }
                }
                catch (Exception)
                {
                    // 忽略单个值读取失败。
                }
            }
            return string.Empty;
        }

        /// <summary>目录下按平台 exe 名找一个存在的可执行文件。</summary>
        private static string MatchExe(string directory)
        {
            if (string.IsNullOrEmpty(directory))
            {
                return string.Empty;
            }

            string[] exeNames = CadPlatform.ExeNames;
            for (int i = 0; i < exeNames.Length; i++)
            {
                try
                {
                    string exe = Path.Combine(directory, exeNames[i]);
                    if (File.Exists(exe))
                    {
                        return exe;
                    }
                }
                catch (Exception)
                {
                    // 非法路径跳过。
                }
            }
            return string.Empty;
        }

        private static string FindFromCommonPaths()
        {
            string[] programRoots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            };

            // 只往厂商目录下走两层：Program Files 全盘递归太慢，
            // 而三家的安装布局都是 <Program Files>\<厂商>\<产品+版本>\xxx.exe。
            string[] vendorDirs = CadPlatform.ProgramDirs;

            for (int i = 0; i < programRoots.Length; i++)
            {
                if (string.IsNullOrEmpty(programRoots[i]) || !Directory.Exists(programRoots[i]))
                {
                    continue;
                }

                for (int v = 0; v < vendorDirs.Length; v++)
                {
                    string[] vendors;
                    try
                    {
                        vendors = Directory.GetDirectories(programRoots[i], vendorDirs[v] + "*");
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    Array.Sort(vendors, StringComparer.OrdinalIgnoreCase);
                    for (int j = vendors.Length - 1; j >= 0; j--)
                    {
                        // 有的产品直接装在厂商目录下，先看这一层
                        string exe = MatchExe(vendors[j]);
                        if (!string.IsNullOrEmpty(exe))
                        {
                            return exe;
                        }

                        string[] children;
                        try
                        {
                            children = Directory.GetDirectories(vendors[j]);
                        }
                        catch (Exception)
                        {
                            continue;
                        }

                        Array.Sort(children, StringComparer.OrdinalIgnoreCase);
                        for (int k = children.Length - 1; k >= 0; k--)
                        {
                            exe = MatchExe(children[k]);
                            if (!string.IsNullOrEmpty(exe))
                            {
                                return exe;
                            }
                        }
                    }
                }
            }
            return string.Empty;
        }

        /// <summary>启动 CAD。filePath 为空时只启动程序。返回错误信息，成功返回空字符串。</summary>
        public static string Launch(string executable, string filePath)
        {
            string exe = FindCadExecutable(executable);
            if (string.IsNullOrEmpty(exe))
            {
                return "找不到 " + CadPlatform.ExeNames[0] + "。请在设置中手动指定 CAD 可执行文件，"
                       + "或先手动打开 " + CadPlatform.DisplayName + "。";
            }

            try
            {
                ProcessStartInfo info = new ProcessStartInfo();
                info.FileName = exe;
                info.WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty;
                if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                {
                    info.Arguments = "\"" + filePath + "\"";
                }
                Process.Start(info);
                return string.Empty;
            }
            catch (Exception ex)
            {
                return "启动 " + CadPlatform.DisplayName + " 失败：" + ex.Message;
            }
        }
    }
}
