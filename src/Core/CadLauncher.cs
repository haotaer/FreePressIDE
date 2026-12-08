using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace FreePress.Debugger.Core
{
    /// <summary>
    /// 查找并启动 AutoCAD。独立编辑器模式下不需要先手动打开 CAD：
    /// 可直接定位注册表里登记的 acad.exe 并把当前 .lsp 作为参数打开。
    /// </summary>
    public static class CadLauncher
    {
        /// <summary>CAD 是否已在运行（按进程名判断，不含本进程）。</summary>
        public static bool IsCadRunning()
        {
            try
            {
                Process[] processes = Process.GetProcessesByName("acad");
                return processes != null && processes.Length > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>已连接的 CAD 主窗口标题（未运行时为空）。</summary>
        public static string RunningCadTitle()
        {
            try
            {
                Process[] processes = Process.GetProcessesByName("acad");
                if (processes == null || processes.Length == 0)
                {
                    return string.Empty;
                }

                for (int i = 0; i < processes.Length; i++)
                {
                    if (processes[i].MainWindowHandle != IntPtr.Zero && !string.IsNullOrEmpty(processes[i].MainWindowTitle))
                    {
                        return processes[i].MainWindowTitle;
                    }
                }
            }
            catch (Exception)
            {
                // 忽略：只用于状态显示。
            }
            return string.Empty;
        }

        /// <summary>定位 acad.exe。hint 为用户在设置里指定的路径。</summary>
        public static string FindCadExecutable(string hint)
        {
            // 先走统一的 CadHosts（版本最高、跳过已停用的 2016），其余旧逻辑只作兜底。
            string picked = FreePressIde.Lisp.CadHosts.PickAutoCadExe(hint);
            if (!string.IsNullOrEmpty(picked))
            {
                return picked;
            }
            if (!string.IsNullOrEmpty(hint) && File.Exists(hint))
            {
                return hint;
            }

            string fromRegistry = FindFromRegistry();
            if (!string.IsNullOrEmpty(fromRegistry))
            {
                return fromRegistry;
            }

            return FindFromCommonPaths();
        }

        private static string FindFromRegistry()
        {
            string[] roots = new string[]
            {
                @"SOFTWARE\Autodesk\AutoCAD",
                @"SOFTWARE\WOW6432Node\Autodesk\AutoCAD"
            };

            RegistryHive[] hives = new RegistryHive[]
            {
                RegistryHive.LocalMachine,
                RegistryHive.CurrentUser
            };

            for (int h = 0; h < hives.Length; h++)
            {
                for (int r = 0; r < roots.Length; r++)
                {
                    string found = ScanAutoCadKey(hives[h], roots[r]);
                    if (!string.IsNullOrEmpty(found))
                    {
                        return found;
                    }
                }
            }
            return string.Empty;
        }

        private static string ScanAutoCadKey(RegistryHive hive, string subKey)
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

                    // 版本键（如 R24.3）→ 产品键（如 ACAD-8101:804）→ AcadLocation
                    string[] versions = root.GetSubKeyNames();
                    Array.Sort(versions, StringComparer.OrdinalIgnoreCase);
                    for (int i = versions.Length - 1; i >= 0; i--)
                    {
                        // AutoCAD 2016（R20.1）已停用，兜底路径也不能把它带进来。
                        if (string.Equals(versions[i], "R20.1", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        using (RegistryKey version = root.OpenSubKey(versions[i]))
                        {
                            if (version == null)
                            {
                                continue;
                            }

                            string[] products = version.GetSubKeyNames();
                            for (int j = 0; j < products.Length; j++)
                            {
                                using (RegistryKey product = version.OpenSubKey(products[j]))
                                {
                                    if (product == null)
                                    {
                                        continue;
                                    }

                                    object location = product.GetValue("AcadLocation");
                                    string directory = location as string;
                                    if (!string.IsNullOrEmpty(directory))
                                    {
                                        string exe = Path.Combine(directory, "acad.exe");
                                        if (File.Exists(exe))
                                        {
                                            return exe;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                // 权限不足或键不存在时忽略。
            }
            return string.Empty;
        }

        private static string FindFromCommonPaths()
        {
            try
            {
                string[] roots = new string[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Autodesk"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Autodesk")
                };

                for (int i = 0; i < roots.Length; i++)
                {
                    if (!Directory.Exists(roots[i]))
                    {
                        continue;
                    }

                    string[] directories = Directory.GetDirectories(roots[i], "AutoCAD*");
                    Array.Sort(directories, StringComparer.OrdinalIgnoreCase);
                    for (int j = directories.Length - 1; j >= 0; j--)
                    {
                        if (directories[j].IndexOf("AutoCAD 2016", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            continue;
                        }
                        string exe = Path.Combine(directories[j], "acad.exe");
                        if (File.Exists(exe))
                        {
                            return exe;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // 忽略。
            }
            return string.Empty;
        }

        /// <summary>启动 CAD。filePath 为空时只启动程序。返回错误信息，成功返回空字符串。</summary>
        public static string Launch(string executable, string filePath)
        {
            string exe = FindCadExecutable(executable);
            if (string.IsNullOrEmpty(exe))
            {
                return "找不到 acad.exe。请在设置中手动指定 CAD 可执行文件，或先手动打开 AutoCAD。";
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
                return "启动 AutoCAD 失败：" + ex.Message;
            }
        }
    }
}
