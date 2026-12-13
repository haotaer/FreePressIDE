using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Microsoft.Win32;
#if CAD_ZWCAD
using HostAppServices = ZwSoft.ZwCAD.DatabaseServices.HostApplicationServices;
#elif CAD_GSTARCAD
using HostAppServices = Gssoft.Gscad.DatabaseServices.HostApplicationServices;
#else
using HostAppServices = Autodesk.AutoCAD.DatabaseServices.HostApplicationServices;
#endif

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// FreePress FDCL 的自安装 / 自卸载（NETLOAD 一次之后长期随 CAD 启动）。
    ///
    /// 做法与 AutoCAD 原生机制一致，落在用户级注册表（HKCU，不需要管理员）：
    ///   HKCU\&lt;产品根键&gt;\Applications\FreePress.Fdcl
    ///       DESCRIPTION = "FreePress FDCL - ODCL/DCL 兼容层"
    ///       LOADER      = &lt;本 DLL 全路径&gt;
    ///       MANAGED     = 1      (DWORD，托管程序集)
    ///       LOADCTRLS   = 12     (DWORD，4 开图 + 8 命令按需；**不含 2**，见 LoadCtrls 注释)
    /// 这一项就是 AutoCAD「启动组」（Startup Suite）里看到的那一项，卸载也可以在界面里删。
    ///
    /// 支持路径：
    ///   - 把 DLL 所在目录（以及存在的 Lisp 子目录）追加进 Preferences.Files.SupportPath；
    ///   - AutoCAD 2021+ 同时追加进 TRUSTEDPATHS（否则从该目录加载 LISP 会被安全策略拦）。
    ///   Preferences / TRUSTEDPATHS 都走反射 + try/catch：中望、浩辰、老版本 CAD 上拿不到就跳过。
    ///
    /// 卸载（FDCLUNINSTALL）反向清理：删注册表项、从两条路径里移除、删释放的垫片文件，
    /// 并提示重启 CAD 生效（当前会话里已加载的程序集无法卸载）。
    /// </summary>
    internal static class FdclInstaller
    {
        /// <summary>Applications 下的键名，也是启动组里显示的名字。</summary>
        public const string RegKeyName = "FreePress.Fdcl";

        public const string Description = "FreePress FDCL - ODCL/DCL 兼容层";

        /// <summary>
        /// 4 = 每次开图加载，8 = 执行命令时按需加载。**不写 2（随 CAD 启动）**：
        /// 启动阶段 AutoCAD 还没到空闲命令上下文，托管的 Initialize 里任何往命令行
        /// 塞字符串的动作都会变成"半截命令"停在启动界面（光标闪、绘图区不出来）。
        /// 开图时加载已经足够早，而且那时文档/命令行都已就绪。
        /// </summary>
        public const int LoadCtrls = 12;

        private const string LogTag = "自启动: ";

        /// <summary>记录"本插件真正新增"的路径，卸载时只删这些，不动用户自己的配置。</summary>
        private const string AddedPathsValue = "AddedPaths";

        // ---------------- 路径 ----------------

        public static string DllPath
        {
            get
            {
                try
                {
                    string path = typeof(FdclInstaller).Assembly.Location;
                    if (!string.IsNullOrEmpty(path) && File.Exists(path)) return Path.GetFullPath(path);
                }
                catch { }
                return null;
            }
        }

        /// <summary>需要加进支持路径的目录：DLL 所在目录 + 它下面的 Lisp。</summary>
        public static string[] SupportDirs
        {
            get
            {
                var list = new List<string>();
                string dll = DllPath;
                if (string.IsNullOrEmpty(dll)) return list.ToArray();
                string dir = Path.GetDirectoryName(dll);
                if (!string.IsNullOrEmpty(dir))
                {
                    list.Add(dir);
                    string lisp = Path.Combine(dir, "Lisp");
                    try { if (Directory.Exists(lisp)) list.Add(lisp); } catch { }
                }
                return list.ToArray();
            }
        }

        // ---------------- 产品根键 ----------------

        /// <summary>形如 Software\Autodesk\AutoCAD\R24.3\ACAD-8101:804，取不到返回 null。</summary>
        public static string ProductRootKey
        {
            get
            {
                try
                {
                    string key = HostAppServices.Current.UserRegistryProductRootKey;
                    if (!string.IsNullOrEmpty(key)) return key;
                }
                catch (Exception ex) { FdclSession.Log(LogTag + "取产品根键失败 " + ex.Message); }
                return null;
            }
        }

        public static string ApplicationsKey
        {
            get
            {
                string root = ProductRootKey;
                return string.IsNullOrEmpty(root) ? null : root + "\\Applications";
            }
        }

        // ---------------- 状态 ----------------

        public sealed class Status
        {
            public bool HasProductKey;
            public bool Registered;
            public bool LoaderMatches;
            public string Loader = string.Empty;
            public int LoaderCtrls;
            public bool InSupportPath;
            public bool InTrustedPath;
            public string Error;
        }

        public static Status Query()
        {
            // 无界面宿主里连状态查询都别做梦：这条链上任何一次 CAD 调用
            // 都可能安静地把进程带走（accoreconsole 实测：NETLOAD 后取状态就 AV）。
            if (IsHeadless())
            {
                return new Status { Error = "无界面宿主（不做状态查询）" };
            }

            var st = new Status { HasProductKey = ProductRootKey != null };
            string apps = ApplicationsKey;
            if (apps == null)
            {
                st.Error = "取不到当前 CAD 的产品根键";
                return st;
            }

            try
            {
                using (RegistryKey app = Registry.CurrentUser.OpenSubKey(apps + "\\" + RegKeyName))
                {
                    if (app != null)
                    {
                        st.Registered = true;
                        st.Loader = (app.GetValue("LOADER") as string) ?? string.Empty;
                        object ctrls = app.GetValue("LOADCTRLS");
                        st.LoaderCtrls = ctrls is int ? (int)ctrls : 0;
                        string dll = DllPath;
                        st.LoaderMatches = !string.IsNullOrEmpty(dll)
                            && string.Equals(st.Loader, dll, StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
            catch (Exception ex) { st.Error = ex.Message; }
            string[] dirs = SupportDirs;
            string support = ReadSupportPath();
            if (!string.IsNullOrEmpty(support))
            {
                List<string> items = SplitPaths(support);
                st.InSupportPath = true;
                foreach (string d in dirs)
                {
                    if (!Contains(items, d)) { st.InSupportPath = false; break; }
                }
            }
            string trusted = GetSysVar("TRUSTEDPATHS");
            if (trusted != null)
            {
                List<string> items = SplitPaths(trusted);
                st.InTrustedPath = true;
                foreach (string d in dirs)
                {
                    if (!Contains(items, d)) { st.InTrustedPath = false; break; }
                }
            }

            return st;
        }

        // ---------------- 安装 ----------------

        /// <summary>
        /// 注册自启动 + 加支持路径。返回给命令行显示的多行文本（已带 [Fdcl] 前缀之外的内容）。
        /// 幂等：已注册且路径一致时不重复写。
        /// </summary>
        public static string Install()
        {
            return InstallRegistry() + "\n" + EnsurePaths();
        }

        /// <summary>只写启动组项（不依赖 Preferences，NETLOAD 阶段也能成功）。</summary>
        public static string InstallRegistry()
        {
            string dll = DllPath;
            if (string.IsNullOrEmpty(dll))
            {
                return "安装失败：取不到 DLL 路径（可能运行在内存加载场景）";
            }

            string apps = ApplicationsKey;
            if (string.IsNullOrEmpty(apps))
            {
                return "启动组：跳过（取不到产品根键 " + HostAppServices.Current.GetType().Name + "）";
            }

            try
            {
                using (RegistryKey app = Registry.CurrentUser.CreateSubKey(apps + "\\" + RegKeyName))
                {
                    if (app == null) throw new Exception("CreateSubKey 返回 null");
                    app.SetValue("DESCRIPTION", Description, RegistryValueKind.String);
                    app.SetValue("LOADER", dll, RegistryValueKind.String);
                    app.SetValue("MANAGED", 1, RegistryValueKind.DWord);
                    app.SetValue("LOADCTRLS", LoadCtrls, RegistryValueKind.DWord);
                }
                FdclSession.Log(LogTag + "已注册 " + apps + "\\" + RegKeyName + " -> " + dll);
                return "启动组：HKCU\\" + apps + "\\" + RegKeyName
                       + "（LOADER=" + dll + "，LOADCTRLS=" + LoadCtrls + "）";
            }
            catch (Exception ex)
            {
                FdclSession.Log(LogTag + "写注册表失败 " + ex);
                return "启动组：失败（" + ex.Message + "）";
            }
        }

        /// <summary>支持路径 + 受信任路径（需要 Preferences / 系统变量可用，通常在命令上下文里）。</summary>
        public static string EnsurePaths()
        {
            // 无界面宿主（accoreconsole、脚本批处理、以服务方式跑）里没有 AcadApplication
            // 自动化对象，去取 Preferences.Files 会直接把进程访问违例掉（实测 AutoCAD 2025
            // 的 accoreconsole 在 NETLOAD 后崩在 Install → EnsurePaths 这一步）。
            // 这类场景本来也不需要支持路径，跳过并把原因写日志。
            if (IsHeadless())
            {
                FdclSession.Log(LogTag + "无界面宿主（MainWindow 为空），跳过支持路径/受信任路径");
                return "支持路径：跳过（无界面宿主，如 accoreconsole）\n受信任路径：跳过（同上）";
            }
            return AddSupportPaths() + "\n" + AddTrustedPaths();
        }

        /// <summary>
        /// 是否是"没有主窗口"的宿主。取不到状态时按无界面处理（宁可不设路径，也别崩）。
        ///
        /// ★ 结论会被缓存：一旦判定无界面，本次会话就不再反复去碰
        ///   Application.MainWindow / AcadApplication 这些入口。acoreconsole 里
        ///   重复访问 COM 自动化对象会直接访问违例（try/catch 拦不住），
        ///   所以"只问一次"本身就是防护的一部分。
        ///   真机上如果是在窗口创建前加载（自启动），Idle 里会 ClearHeadlessVerdict 再问一次。
        /// </summary>
        private static bool? _headless;

        private static bool IsHeadless()
        {
            if (_headless.HasValue)
            {
                return _headless.Value;
            }

            bool verdict;
            try
            {
                verdict = AcApp.MainWindow == null;
            }
            catch (Exception)
            {
                verdict = true;
            }

            _headless = verdict;
            return verdict;
        }

        /// <summary>丢掉缓存的"无界面"结论，下次重新判定（Idle / 命令上下文里调用）。</summary>
        public static void ClearHeadlessVerdict()
        {
            _headless = null;
        }

        /// <summary>两条路径是否都已就绪（用于决定要不要在 Idle 里补一次）。</summary>
        public static bool PathsReady()
        {
            try
            {
                Status st = Query();
                if (!st.InSupportPath) return false;
                if (GetSysVar("TRUSTEDPATHS") != null && !st.InTrustedPath) return false;
                return true;
            }
            catch { return false; }
        }

        /// <summary>卸载：反向清理。返回说明文本。</summary>
        public static string Uninstall()
        {
            var sb = new StringBuilder();

            // 先取"本插件新增过"的路径，删键之后就取不到了
            List<string> added = ReadAddedPaths();
            if (added.Count == 0)
            {
                // 没记录 = 安装时这些路径本来就存在，属于用户自己的配置，卸载不动
                added = new List<string>();
            }

            string apps = ApplicationsKey;
            if (string.IsNullOrEmpty(apps))
            {
                sb.Append("启动组：跳过（取不到产品根键）");
            }
            else
            {
                try
                {
                    using (RegistryKey parent = Registry.CurrentUser.OpenSubKey(apps, true))
                    {
                        if (parent == null)
                        {
                            sb.Append("启动组：本来就没有（" + apps + " 不存在）");
                        }
                        else if (parent.OpenSubKey(RegKeyName) == null)
                        {
                            sb.Append("启动组：本来就没有（" + RegKeyName + " 不存在）");
                        }
                        else
                        {
                            parent.DeleteSubKeyTree(RegKeyName);
                            sb.Append("启动组：已删除 HKCU\\" + apps + "\\" + RegKeyName);
                        }
                    }
                    FdclSession.Log(LogTag + "已删除 " + apps + "\\" + RegKeyName);
                }
                catch (Exception ex)
                {
                    sb.Append("启动组：删除失败（" + ex.Message + "）");
                    FdclSession.Log(LogTag + "删注册表失败 " + ex);
                }
            }

            sb.Append("\n").Append(RemoveSupportPaths(added));
            sb.Append("\n").Append(RemoveTrustedPaths(added));

            // 释放出来的垫片文件（当前会话已加载，删掉不影响本次运行）
            try
            {
                string bootstrap = FdclExtension.BootstrapPath;
                if (File.Exists(bootstrap))
                {
                    File.Delete(bootstrap);
                    sb.Append("\n垫片文件：已删除 " + bootstrap);
                }
            }
            catch (Exception ex)
            {
                sb.Append("\n垫片文件：未删除（" + ex.Message + "）");
            }

            sb.Append("\n已卸载自启动。当前会话仍可用，重启 CAD 后不再自动加载。");
            return sb.ToString();
        }

        // ---------------- 支持路径 ----------------

        private static string AddSupportPaths()
        {
            string[] dirs = SupportDirs;
            if (dirs.Length == 0)
            {
                FdclSession.Log(LogTag + "支持路径：无 DLL 目录");
                return "支持路径：跳过（无 DLL 目录）";
            }

            string current = ReadSupportPath();
            if (current == null)
            {
                FdclSession.Log(LogTag + "支持路径：取不到 Preferences.Files.SupportPath");
                return "支持路径：跳过（当前 CAD 不支持 Preferences.Files.SupportPath）";
            }

            List<string> items = SplitPaths(current);
            var added = new List<string>();
            foreach (string d in dirs)
            {
                if (Contains(items, d)) continue;
                items.Add(d);
                added.Add(d);
            }
            if (added.Count == 0)
            {
                FdclSession.Log(LogTag + "支持路径：已存在 " + dirs.Length + " 条");
                return "支持路径：已存在（" + dirs.Length + " 条都在）";
            }

            if (!WriteSupportPath(JoinPaths(items)))
            {
                FdclSession.Log(LogTag + "支持路径：写入失败");
                return "支持路径：写入失败（已加入内存但未保存，可能无权限）";
            }

            AppendAddedPaths(added);
            FdclSession.Log(LogTag + "支持路径 +" + added.Count + "：" + string.Join("；", added.ToArray()));
            return "支持路径：已添加 " + string.Join("；", added.ToArray());
        }

        private static string RemoveSupportPaths(List<string> dirs)
        {
            string current = ReadSupportPath();
            if (current == null) return "支持路径：跳过";
            List<string> items = SplitPaths(current);
            List<string> kept = new List<string>();
            var removed = new List<string>();
            foreach (string item in items)
            {
                if (ContainsPath(dirs, item)) { removed.Add(item); continue; }
                kept.Add(item);
            }
            if (removed.Count == 0) return "支持路径：本来就没有本插件目录";
            WriteSupportPath(JoinPaths(kept));
            FdclSession.Log(LogTag + "支持路径 -" + removed.Count);
            return "支持路径：已移除 " + string.Join("；", removed.ToArray());
        }

        /// <summary>
        /// 读 Preferences.Files.SupportPath。
        /// AutoCAD 的 Application.Preferences 返回 object，只能后期绑定；
        /// 走相同的注册表链：Application.AcadApplication → .Preferences → .Files → .SupportPath。
        /// </summary>
        private static string ReadSupportPath()
        {
            try
            {
                object files = GetPreferencesFiles();
                if (files == null) return null;
                string value = GetLateBound(files, "SupportPath") as string;
                if (value == null) FdclSession.Log(LogTag + "SupportPath 取值为空（Files="
                                                    + files.GetType().FullName + "）");
                return value;
            }
            catch (Exception ex) { FdclSession.Log(LogTag + "读 SupportPath 失败 " + ex.Message); }
            return null;
        }

        private static bool WriteSupportPath(string value)
        {
            try
            {
                object files = GetPreferencesFiles();
                if (files == null) return false;
                SetLateBound(files, "SupportPath", value);
                return true;
            }
            catch (Exception ex) { FdclSession.Log(LogTag + "写 SupportPath 失败 " + ex.Message); }
            return false;
        }

        /// <summary>__ComObject（COM 后期绑定）与普通对象都能用的取属性。</summary>
        private static object GetLateBound(object target, string name)
        {
            if (target == null) return null;
            PropertyInfo p = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (p != null && p.CanRead) return p.GetValue(target, null);
            return target.GetType().InvokeMember(name, BindingFlags.GetProperty, null, target, null);
        }

        private static void SetLateBound(object target, string name, object value)
        {
            if (target == null) throw new ArgumentNullException("target");
            PropertyInfo p = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (p != null && p.CanWrite) { p.SetValue(target, value, null); return; }
            target.GetType().InvokeMember(name, BindingFlags.SetProperty, null, target, new[] { value });
        }

        /// <summary>AcadApplication.Preferences.Files（COM 对象，属性全是后期绑定）。</summary>
        private static object GetPreferencesFiles()
        {
            // 唯一的 COM 入口都从这里走：无界面宿主直接不给尝试的机会，
            // 因为那一步的失败形式是访问违例，catch 不住。
            if (IsHeadless())
            {
                FdclSession.Log(LogTag + "无界面宿主，跳过 Preferences.Files");
                return null;
            }

            try
            {
                object app = GetStaticProperty(typeof(AcApp), "AcadApplication");
                if (app == null)
                {
                    FdclSession.Log(LogTag + "取不到 Application.AcadApplication");
                    return null;
                }
                object prefs = GetInstanceProperty(app, "Preferences");
                if (prefs == null)
                {
                    FdclSession.Log(LogTag + "取不到 AcadApplication.Preferences");
                    return null;
                }
                object files = GetInstanceProperty(prefs, "Files");
                if (files == null) FdclSession.Log(LogTag + "取不到 Preferences.Files");
                return files;
            }
            catch (Exception ex)
            {
                FdclSession.Log(LogTag + "取 Preferences 失败 " + ex.Message);
                return null;
            }
        }

        private static object GetStaticProperty(Type type, string name)
        {
            PropertyInfo p = type.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
            return p == null ? null : p.GetValue(null, null);
        }

        private static object GetInstanceProperty(object target, string name)
        {
            if (target == null) return null;
            PropertyInfo p = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (p == null)
            {
                // COM 对象的类型可能不暴露属性，用 IDispatch 再试一次
                try { return target.GetType().InvokeMember(name, BindingFlags.GetProperty, null, target, null); }
                catch { return null; }
            }
            return p.GetValue(target, null);
        }

        // ---------------- 受信任路径 ----------------

        private static string AddTrustedPaths()
        {
            string[] dirs = SupportDirs;
            if (dirs.Length == 0)
            {
                FdclSession.Log(LogTag + "受信任路径：无 DLL 目录");
                return "受信任路径：跳过";
            }

            string current = GetSysVar("TRUSTEDPATHS");
            if (current == null)
            {
                FdclSession.Log(LogTag + "受信任路径：当前 CAD 无 TRUSTEDPATHS");
                return "受信任路径：跳过（当前 CAD 无 TRUSTEDPATHS）";
            }

            List<string> items = SplitPaths(current);
            var added = new List<string>();
            foreach (string d in dirs)
            {
                if (Contains(items, d)) continue;
                items.Add(d);
                added.Add(d);
            }
            if (added.Count == 0)
            {
                FdclSession.Log(LogTag + "受信任路径：已存在");
                return "受信任路径：已存在";
            }
            if (!SetSysVar("TRUSTEDPATHS", JoinPaths(items)))
            {
                FdclSession.Log(LogTag + "受信任路径：写入失败");
                return "受信任路径：写入失败";
            }
            AppendAddedPaths(added);
            FdclSession.Log(LogTag + "受信任路径 +" + added.Count + "：" + string.Join("；", added.ToArray()));
            return "受信任路径：已添加 " + string.Join("；", added.ToArray());
        }

        private static string RemoveTrustedPaths(List<string> dirs)
        {
            string current = GetSysVar("TRUSTEDPATHS");
            if (current == null) return "受信任路径：跳过";
            List<string> items = SplitPaths(current);
            List<string> kept = new List<string>();
            int removed = 0;
            foreach (string item in items)
            {
                if (ContainsPath(dirs, item)) { removed++; continue; }
                kept.Add(item);
            }
            if (removed == 0) return "受信任路径：本来就没有本插件目录";
            SetSysVar("TRUSTEDPATHS", JoinPaths(kept));
            return "受信任路径：已移除 " + removed + " 条";
        }

        // ---------------- 系统变量（反射） ----------------

        private static string GetSysVar(string name)
        {
            // 无界面宿主里 acedGetVar 对 TRUSTEDPATHS 这类"仅 GUI 有意义"的变量
            // 不是报错、而是直接访问违例（accoreconsole 实测），catch 拦不住。
            if (IsHeadless())
            {
                return null;
            }

#if CAD_ZWCAD || CAD_GSTARCAD
            return GetSysVarByReflection(name);
#else
            try
            {
                object v = AcApp.GetSystemVariable(name);
                if (v == null) return null;
                string s = v as string;
                return s ?? v.ToString();
            }
            catch (Exception ex)
            {
                FdclSession.Log(LogTag + "读系统变量 " + name + " 失败（API）：" + ex.Message);
                return GetSysVarByReflection(name);
            }
#endif
        }

        private static bool SetSysVar(string name, string value)
        {
            if (IsHeadless())
            {
                return false;
            }

#if CAD_ZWCAD || CAD_GSTARCAD
            return SetSysVarByReflection(name, value);
#else
            try
            {
                AcApp.SetSystemVariable(name, value);
                return true;
            }
            catch (Exception ex)
            {
                FdclSession.Log(LogTag + "写系统变量 " + name + " 失败（API）：" + ex.Message);
                return SetSysVarByReflection(name, value);
            }
#endif
        }

        private static string GetSysVarByReflection(string name)
        {
            try
            {
                MethodInfo m = typeof(AcApp).GetMethod("GetSystemVariable",
                    BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
                if (m == null) return null;
                object v = m.Invoke(null, new object[] { name });
                return v as string;
            }
            catch { return null; }
        }

        private static bool SetSysVarByReflection(string name, string value)
        {
            try
            {
                MethodInfo m = typeof(AcApp).GetMethod("SetSystemVariable",
                    BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(object) }, null);
                if (m == null) return false;
                m.Invoke(null, new object[] { name, value });
                return true;
            }
            catch (Exception ex) { FdclSession.Log(LogTag + "写系统变量 " + name + " 失败 " + ex.Message); }
            return false;
        }

        // ---------------- 路径串工具 ----------------

        /// <summary>读"本插件新增过"的路径记录（随启动组项一起存放）。</summary>
        private static List<string> ReadAddedPaths()
        {
            var list = new List<string>();
            string apps = ApplicationsKey;
            if (string.IsNullOrEmpty(apps)) return list;
            try
            {
                using (RegistryKey app = Registry.CurrentUser.OpenSubKey(apps + "\\" + RegKeyName))
                {
                    if (app == null) return list;
                    string raw = app.GetValue(AddedPathsValue) as string;
                    if (string.IsNullOrEmpty(raw)) return list;
                    foreach (string part in raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string item = part.Trim();
                        if (item.Length > 0 && !ContainsPath(list, item)) list.Add(item);
                    }
                }
            }
            catch (Exception ex) { FdclSession.Log(LogTag + "读 AddedPaths 失败 " + ex.Message); }
            return list;
        }

        /// <summary>把本次新增的路径并进记录（键不存在时跳过，不额外创建）。</summary>
        private static void AppendAddedPaths(List<string> added)
        {
            if (added == null || added.Count == 0) return;
            string apps = ApplicationsKey;
            if (string.IsNullOrEmpty(apps)) return;
            try
            {
                using (RegistryKey app = Registry.CurrentUser.OpenSubKey(apps + "\\" + RegKeyName, true))
                {
                    if (app == null) return;
                    List<string> all = ReadAddedPaths();
                    foreach (string d in added)
                        if (!ContainsPath(all, d)) all.Add(d);
                    app.SetValue(AddedPathsValue, JoinPaths(all), RegistryValueKind.String);
                }
            }
            catch (Exception ex) { FdclSession.Log(LogTag + "写 AddedPaths 失败 " + ex.Message); }
        }

        private static bool ContainsPath(List<string> items, string path)
        {
            if (items == null || string.IsNullOrEmpty(path)) return false;
            string want = path.TrimEnd('\\', '/');
            foreach (string item in items)
                if (string.Equals(item.TrimEnd('\\', '/'), want, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static List<string> SplitPaths(string raw)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(raw)) return list;
            foreach (string part in raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string item = part.Trim();
                if (item.Length > 0) list.Add(item);
            }
            return list;
        }

        private static string JoinPaths(List<string> items)
        {
            return string.Join(";", items.ToArray());
        }

        private static bool Contains(List<string> items, string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string want = path.TrimEnd('\\', '/');
            foreach (string item in items)
            {
                if (string.Equals(item.TrimEnd('\\', '/'), want, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static bool Contains(string[] items, string path)
        {
            if (items == null) return false;
            foreach (string item in items)
                if (string.Equals(item.TrimEnd('\\', '/'), (path ?? string.Empty).TrimEnd('\\', '/'),
                                  StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // ---------------- 命令行摘要 ----------------

        /// <summary>加载完成后显示的一行状态。</summary>
        public static string ShortStatus()
        {
            Status st = Query();
            if (!st.HasProductKey) return "自启动：未注册（取不到产品根键）";
            if (!st.Registered) return "自启动：未注册";
            if (!st.LoaderMatches) return "自启动：已注册但指向其它路径（" + st.Loader + "）";
            return "自启动：已注册（LOADCTRLS=" + st.LoaderCtrls + "）"
                   + (st.InSupportPath ? "，支持路径已含本目录" : "，支持路径缺本目录");
        }

        /// <summary>FDCLINFO 用的多行详情。</summary>
        public static string DetailStatus()
        {
            var sb = new StringBuilder();
            Status st = Query();
            sb.Append("产品根键：").Append(ProductRootKey ?? "（取不到）").AppendLine();
            sb.Append("DLL 路径：").Append(DllPath ?? "（取不到）").AppendLine();
            sb.Append("启动组项：").Append(st.Registered ? "已注册" : "未注册");
            if (st.Registered)
            {
                sb.Append("（LOADER=").Append(st.Loader)
                  .Append("，LOADCTRLS=").Append(st.LoaderCtrls)
                  .Append(st.LoaderMatches ? "，指向当前 DLL" : "，⚠ 不是当前 DLL").Append("）");
            }
            sb.AppendLine();
            sb.Append("支持路径：").Append(st.InSupportPath ? "已含本目录" : "未含本目录").AppendLine();
            sb.Append("受信任路径：").Append(st.InTrustedPath ? "已含本目录" : "未含/无 TRUSTEDPATHS");
            return sb.ToString();
        }

        /// <summary>自检用：启动组项四值一行摘要。</summary>
        public static string DescribeRegistry()
        {
            string apps = ApplicationsKey;
            if (string.IsNullOrEmpty(apps)) return "skip（取不到产品根键）";
            try
            {
                using (RegistryKey app = Registry.CurrentUser.OpenSubKey(apps + "\\" + RegKeyName))
                {
                    if (app == null) return "未注册（" + apps + "\\" + RegKeyName + " 不存在）";
                    object loader = app.GetValue("LOADER");
                    object managed = app.GetValue("MANAGED");
                    object ctrls = app.GetValue("LOADCTRLS");
                    object desc = app.GetValue("DESCRIPTION");
                    return "LOADER=" + (loader ?? "?") + " MANAGED=" + (managed ?? "?")
                           + " LOADCTRLS=" + (ctrls ?? "?") + " DESC=" + (desc ?? "?");
                }
            }
            catch (Exception ex) { return "读取失败 " + ex.Message; }
        }

        /// <summary>自检用：支持路径是否含本目录。</summary>
        public static string DescribeSupportPath()
        {
            try
            {
                string raw = ReadSupportPath();
                if (raw == null) return "取不到 Preferences.Files.SupportPath";
                List<string> items = SplitPaths(raw);
                var hit = new List<string>();
                foreach (string dir in SupportDirs)
                    if (Contains(items, dir)) hit.Add(dir);
                return "共 " + items.Count + " 条，含本插件 " + hit.Count + "/" + SupportDirs.Length
                       + (hit.Count > 0 ? "（" + string.Join("；", hit.ToArray()) + "）" : "");
            }
            catch (Exception ex) { return "读取失败 " + ex.Message; }
        }

        /// <summary>自检用：TRUSTEDPATHS 是否含本目录。</summary>
        public static string DescribeTrustedPaths()
        {
            try
            {
                string raw = GetSysVar("TRUSTEDPATHS");
                if (string.IsNullOrEmpty(raw)) return "无 TRUSTEDPATHS（CAD 2021 以前或取不到）";
                List<string> items = SplitPaths(raw);
                var hit = new List<string>();
                foreach (string dir in SupportDirs)
                    if (Contains(items, dir)) hit.Add(dir);
                return "共 " + items.Count + " 条，含本插件 " + hit.Count + "/" + SupportDirs.Length;
            }
            catch (Exception ex) { return "读取失败 " + ex.Message; }
        }
    }
}
