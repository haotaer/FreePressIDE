// ============================================================================
//  状态文本（CAD 无关实现）
// ----------------------------------------------------------------------------
//  FdclExtension 实现了 IExtensionApplication（AutoCAD 接口），加载它的类型本身
//  就要解析 accoremgd/acdbmgd。所以「查状态」这件事必须放在一个完全不碰 CAD
//  类型的类里：C# 门面、NX 宿主、控制台工具都能调用。
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace FreePressIde.Fdcl.AutoCAD
{
    internal static class FdclInfoText
    {
        /// <summary>
        /// 拼装状态文本。<paramref name="cadVersion"/> 传 null 表示进程里没有 CAD；
        /// <paramref name="lispFunctionCount"/> 为 null 时不统计原语数（统计要靠 CAD 特性，纯 .NET 进程做不到）。
        /// </summary>
        internal static string Build(string cadVersion, Func<int> lispFunctionCount = null)
        {
            Assembly assembly = typeof(FdclInfoText).Assembly;
            var builder = new StringBuilder();
            builder.AppendLine("=== FreePressIde.Fdcl / ODCL 兼容层 ===");
            builder.AppendLine("程序集：" + SafeLocation(assembly));
            builder.AppendLine("版本：" + assembly.GetName().Version
                               + "，目标框架 " + SafeTargetFramework(assembly)
                               + "，x64，LISP 原语 "
                               + (lispFunctionCount == null ? "（无 CAD 进程时不统计）" : SafeCount(lispFunctionCount) + " 个"));
            builder.AppendLine("CAD：" + (string.IsNullOrEmpty(cadVersion) ? "(无 CAD 进程)" : cadVersion)
                               + "，CLR " + Environment.Version);
            builder.AppendLine("垫片：" + BootstrapPath
                               + (File.Exists(BootstrapPath) ? "（已释放）" : "（未释放，执行 FDCLINIT）"));
            builder.AppendLine("垫片注入：" + LoadedMarkerState());

            if (string.IsNullOrEmpty(cadVersion))
            {
                builder.AppendLine("自启动：（无 CAD 进程，需在 CAD 内查询）");
            }
            else
            {
                try { builder.AppendLine("自启动：").AppendLine(SafeInstallerStatus()); }
                catch (Exception ex) { builder.AppendLine("自启动：查询失败（" + ex.Message + "）"); }
            }

            builder.AppendLine("已加载项目：");
            int projectCount = 0;
            foreach (FdclProjectInfo info in FdclSession.LoadedProjects)
            {
                projectCount++;
                builder.AppendLine(string.Format("  · {0}  对话框 {1} 个  格式 {2}  {3}",
                    info.Key, info.Doc.Dialogs.Count, info.Format, info.LoadedPath));
                if (info.Warnings.Count > 0)
                {
                    foreach (string warning in info.Warnings) builder.AppendLine("      提示：" + warning);
                }
            }
            if (projectCount == 0) builder.AppendLine("  （无）");

            builder.AppendLine("打开的对话框：");
            int formCount = 0;
            foreach (var host in FdclSession.OpenForms)
            {
                formCount++;
                builder.AppendLine("  · " + host.FullPath + "  控件 " + host.Tiles.Count + " 个");
            }
            if (formCount == 0) builder.AppendLine("  （无）");

            builder.AppendLine("回调异常：");
            builder.AppendLine("  " + FdclErrorLog.Describe().TrimEnd());
            if (FdclGuard.InterceptCount > 0)
            {
                builder.AppendLine("  内部异常已拦截 " + FdclGuard.InterceptCount + " 次："
                                   + (FdclGuard.LastError ?? "（无详情）"));
            }
            builder.AppendLine("  崩溃日志目录：" + FdclGuard.CrashDirectory
                               + "（异常详情，CAD 不会因为这些异常退出）");
            builder.AppendLine("日志：" + FdclSession.LogPath);
            return builder.ToString();
        }

        /// <summary>垫片文件路径（LISP 侧的 fdcl:project-load 等别名就写在这里）。</summary>
        internal static string BootstrapPath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FreePress");
                try { Directory.CreateDirectory(dir); } catch { }
                return Path.Combine(dir, "Fdcl.bootstrap.lsp");
            }
        }

        /// <summary>垫片是否真的被 LISP 执行过（看注入标记文件的时间）。</summary>
        private static string LoadedMarkerState()
        {
            string marker = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FreePress", "Fdcl.loaded");
            try
            {
                if (!File.Exists(marker))
                {
                    return "未注入（若一直不出现：命令行执行 FDCLINIT，或检查是否被模态框挡住）";
                }
                return "已注入 " + File.GetLastWriteTime(marker).ToString("yyyy-MM-dd HH:mm:ss")
                       + "（dcl-* / fdcl-* 已定义）";
            }
            catch (Exception ex)
            {
                return "读取失败（" + ex.Message + "）";
            }
        }

        private static string SafeInstallerStatus()
        {
            try { return FdclInstaller.DetailStatus(); }
            catch (Exception ex) { return "查询失败（" + ex.Message + "）"; }
        }

        private static string SafeLocation(Assembly assembly)
        {
            try { return assembly.Location; }
            catch { return "(内存加载)"; }
        }

        /// <summary>
        /// 目标框架：程序集级特性里带着 [assembly: ExtensionApplication(...)]（CAD 类型），
        /// 直接读特性会去解析 accoremgd。改成扫文件里的特性字符串，纯 .NET 进程也稳。
        /// </summary>
        private static string SafeTargetFramework(Assembly assembly)
        {
            try
            {
                string path = assembly.Location;
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    foreach (string prefix in new[] { ".NETFramework,Version=", ".NETCoreApp,Version=", ".NETStandard,Version=" })
                    {
                        string found = ScanAscii(bytes, prefix);
                        if (found != null) return found;
                    }
                }
            }
            catch { }
            return "(未知)";
        }

        /// <summary>在二进制里找以 ASCII 前缀开头的字符串（截到 0x00 为止）。</summary>
        private static string ScanAscii(byte[] bytes, string prefix)
        {
            int[] pattern = new int[prefix.Length];
            for (int i = 0; i < prefix.Length; i++) pattern[i] = prefix[i];
            for (int i = 0; i + prefix.Length < bytes.Length; i++)
            {
                bool hit = true;
                for (int j = 0; j < pattern.Length; j++)
                {
                    if (bytes[i + j] != pattern[j]) { hit = false; break; }
                }
                if (!hit) continue;

                var text = new StringBuilder(prefix);
                int k = i + prefix.Length;
                while (k < bytes.Length && k < i + 120 && bytes[k] >= 0x20 && bytes[k] <= 0x7E)
                {
                    text.Append((char)bytes[k]);
                    k++;
                }
                return text.ToString();
            }
            return null;
        }

        private static string SafeCount(Func<int> counter)
        {
            try { return Convert.ToString(counter()); }
            catch { return "?"; }
        }
    }
}
