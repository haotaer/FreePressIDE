using System;
using System.IO;
using System.Reflection;
using System.Text;
// 平台命名空间（Autodesk.AutoCAD / ZwSoft.ZwCAD / Gssoft.Gscad）由 PlatformUsings.cs 统一映射。

[assembly: ExtensionApplication(typeof(FreePressIde.Fdcl.AutoCAD.FdclExtension))]

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// FreePressIde.Fdcl（ODCL/DCL 兼容层）的 AutoCAD 入口。
    ///
    /// NETLOAD 之后 AutoCAD 会调用 Initialize：
    ///   1) 写加载日志（程序集路径、版本、CAD 版本）；
    ///   2) 把 LISP 垫片（Fdcl.bootstrap.lsp）释放到 %APPDATA%\FreePress 并 (load) 它；
    ///   3) 垫片负责把 dcl-* / dcl_* 函数名、以及 Proj/Form、Proj/Form/Tile 符号绑定起来。
    ///
    /// 注意：[LispFunction] 的注册由 AutoCAD 在程序集加载时自动完成，
    /// 这里不需要、也不能手工 acedDefun。
    /// </summary>
    public sealed class FdclExtension : IExtensionApplication
    {
        private const string BootstrapResource = "FreePressIde.Fdcl.Fdcl.bootstrap.lsp";

        public void Initialize()
        {
            try
            {
                // 第一件事：装兜底。后面无论哪一步抛异常（包括 WPF 事件里的），
                // 都只会变成一条日志，不会把 CAD 进程带走。
                FdclGuard.Install();

                Assembly assembly = typeof(FdclExtension).Assembly;
                string path = SafeLocation(assembly);
                FdclSession.Log(string.Format(
                    "Initialize: {0} 版本 {1}，CAD {2}，CLR {3}",
                    path, assembly.GetName().Version, SafeCadVersion(), Environment.Version));

                string bootstrap = WriteBootstrapFile();

                // 首选：命令上下文内直接同步执行 load（批处理 / 脚本场景也能生效）。
                // 失败（NETLOAD 进行中不允许嵌套命令）就走排队 + 一次性 Idle 兜底。
                if (!TryLoadSynchronously(bootstrap))
                {
                    QueueLoad(bootstrap);
                    _pendingBootstrap = bootstrap;
                }

                Lisp.Write("[Fdcl] ODCL/DCL 兼容层已加载（" + assembly.GetName().Version + "）。"
                           + "已注册 LISP 原语 " + CountLispFunctions() + " 个；FDCLINFO 查看状态，FDCLTEST 自检。");

                // 自安装：把自己写进 HKCU 启动组（下次随 CAD 自动加载）+ 加支持路径。
                // 幂等，重复 NETLOAD 只会覆盖成同一个值。
                // 注意：NETLOAD 阶段 Preferences / TRUSTEDPATHS 往往还拿不到，
                // 那部分留给第一次 Idle（下面 _pendingPaths）或 FDCLINSTALL 命令补。
                try
                {
                    string result = FdclInstaller.Install();
                    foreach (string line in result.Split('\n'))
                    {
                        if (line.Trim().Length > 0) FdclSession.Log("自启动: " + line.Trim());
                    }
                    Lisp.Write("[Fdcl] " + FdclInstaller.ShortStatus() + "。");
                    Lisp.Write("[Fdcl] 卸载自启动：FDCLUNINSTALL　重装/修复：FDCLINSTALL");
                }
                catch (Exception installEx)
                {
                    FdclSession.Log("自启动注册异常：" + installEx);
                    Lisp.Write("[Fdcl] 自启动注册失败：" + installEx.Message
                               + "（可稍后手工执行 FDCLINSTALL 重试）");
                }

                // 路径没补全时，等第一次 Idle（命令上下文就绪）再补一次
                try { _pendingPaths = !FdclInstaller.PathsReady(); }
                catch { _pendingPaths = true; }

                try
                {
                    AcApp.Idle -= OnFirstIdle;
                    AcApp.Idle += OnFirstIdle;
                }
                catch (Exception ex)
                {
                    FdclSession.Log("注册 Idle 失败：" + ex.Message);
                }

                // 把 COM 自动化对象注册进 ROT：VBA / Python / C++ 等可
                // GetObject(, "FreePressIde.Fdcl") 直接调用 FDCL。失败只记日志，不影响主流程。
                try { FdclAutomation.Start(); }
                catch (Exception comEx) { FdclSession.Log("COM 自动化注册异常：" + comEx.Message); }
            }
            catch (Exception ex)
            {
                FdclSession.Log("Initialize 异常：" + ex);
                Lisp.Write("[Fdcl] 初始化失败：" + ex.Message);
            }
        }

        public void Terminate()
        {
            try
            {
                FdclAutomation.Stop();        // 从 ROT 注销 COM 自动化对象
                FdclSession.CloseAll();
                FdclIpc.CloseAll();          // 独立界面宿主进程一起收掉，别留孤儿进程
                FdclSession.Log("Terminate");
            }
            catch { }
        }

        // ---------------- 命令 ----------------

        [CommandMethod("FDCLINIT", CommandFlags.Modal)]
        public static void InitCommand()
        {
            string bootstrap = WriteBootstrapFile();
            QueueLoad(bootstrap);
            Lisp.Write("[Fdcl] 垫片已重新释放并排队加载：" + bootstrap);
        }

        [CommandMethod("FDCLINFO", CommandFlags.Modal)]
        public static void InfoCommand()
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc != null) doc.Editor.WriteMessage("\n" + BuildInfoText());
        }

        [CommandMethod("FDCLCOM", CommandFlags.Modal)]
        public static void ComInfoCommand()
        {
            var auto = new FdclAutomation();
            var sb = new StringBuilder();
            sb.AppendLine("\n[Fdcl] COM 自动化（VBA/Python/C++ 等调用入口）：");
            sb.AppendLine("  ROT 注册：" + (FdclComRot.IsRegistered ? "是" : "否"));
            sb.AppendLine("  ROT 名称：" + (FdclComRot.DisplayName ?? "(空)"));
            sb.AppendLine("  获取方式：GetObject(, \"" + (FdclComRot.DisplayName ?? "FreePressIde.Fdcl") + "\")");
            sb.AppendLine("  当前平台：" + auto.Platform);
            sb.AppendLine("  可用 fdcl:/dcl: 函数数：" + auto.FunctionCount);
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc != null) doc.Editor.WriteMessage(sb.ToString());
        }

        [CommandMethod("FDCLCOMREG", CommandFlags.Modal)]
        public static void ComRegCommand()
        {
            bool ok = FdclAutomation.Start();
            Lisp.Write("[Fdcl] COM 自动化(重)注册 ROT：" + (ok ? "ok" : "失败")
                + "（VBA: GetObject(, \"" + (FdclComRot.DisplayName ?? "FreePressIde.Fdcl") + "\")）");
        }

        [CommandMethod("FDCLTEST", CommandFlags.Modal)]
        public static void TestCommand()
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            string report = FdclSelfTest.Run();
            if (doc != null) doc.Editor.WriteMessage("\n" + report);
            try
            {
                // 无头回归：accoreconsole 抓不到命令行时，把报告落到文件
                string file = Environment.GetEnvironmentVariable("FREEPRESS_FDCL_SELFTEST_FILE");
                if (!string.IsNullOrEmpty(file))
                {
                    System.IO.File.WriteAllText(file, report, new UTF8Encoding(false));
                }
            }
            catch
            {
            }
        }

        /// <summary>
        /// 重新注册自启动（写 HKCU 启动组项）+ 补支持路径。DLL 换位置后执行一次即可。
        /// </summary>
        [CommandMethod("FDCLINSTALL", CommandFlags.Modal)]
        public static void InstallCommand()
        {
            string result;
            try { result = FdclInstaller.Install(); }
            catch (Exception ex) { result = "安装失败：" + ex.Message; }

            var doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc != null)
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("\n[Fdcl] 自启动注册完成：");
                sb.AppendLine(result);
                sb.Append("[Fdcl] 下次启动 CAD 会自动加载本 DLL；卸载：FDCLUNINSTALL");
                doc.Editor.WriteMessage(sb.ToString());
            }
            FdclSession.Log("[Fdcl] FDCLINSTALL -> " + result.Replace("\n", " | "));
        }

        /// <summary>
        /// 卸载自启动：删 HKCU 启动组项、从支持路径/受信任路径移除本目录、删释放的垫片文件。
        /// 当前会话里已加载的程序集无法卸载，重启 CAD 后彻底不加载。
        /// </summary>
        [CommandMethod("FDCLUNINSTALL", CommandFlags.Modal)]
        [CommandMethod("FDCLUNINST", CommandFlags.Modal)]
        [CommandMethod("FREEPRESSFDCLUNINSTALL", CommandFlags.Modal)]
        public static void UninstallCommand()
        {
            string result;
            try { result = FdclInstaller.Uninstall(); }
            catch (Exception ex) { result = "卸载失败：" + ex.Message; }

            var doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc != null)
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("\n[Fdcl] 自启动卸载：");
                sb.AppendLine(result);
                sb.Append("[Fdcl] 重启 AutoCAD 后本插件不再自动加载。");
                doc.Editor.WriteMessage(sb.ToString());
            }
            FdclSession.Log("[Fdcl] FDCLUNINSTALL -> " + result.Replace("\n", " | "));
        }

        // ---------------- 垫片 ----------------

        public static string BootstrapPath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FreePress");
                try { Directory.CreateDirectory(dir); } catch { }
                return Path.Combine(dir, "Fdcl.bootstrap.lsp");
            }
        }

        public static string WriteBootstrapFile()
        {
            string target = BootstrapPath;
            Assembly assembly = typeof(FdclExtension).Assembly;
            using (Stream stream = assembly.GetManifestResourceStream(BootstrapResource))
            {
                if (stream == null)
                {
                    // 资源缺失时写一个最小垫片，至少保证 dcl-* 有定义
                    File.WriteAllText(target, MinimalBootstrap, new UTF8Encoding(false));
                    FdclSession.Log("垫片资源缺失，已写最小垫片");
                    return target;
                }
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    string text = reader.ReadToEnd();
                    text = text + Environment.NewLine + BuildDclShims();
                    text = text + Environment.NewLine + BuildFdclShims();
                    File.WriteAllText(target, text, new UTF8Encoding(false));
                }
            }
            return target;
        }

        /// <summary>
        /// 为官方 530 个 dcl-* 名称生成 LISP 包装：未用 [LispFunction] 手写的那部分，
        /// 统一转调 (fdcl:dcl "族-动作" ...)，.NET 侧由 DclCompatApi 按族分派。
        /// 双注册：dcl-Family-Action 与 dcl_Family_Action。
        /// </summary>
        public static string BuildDclShims()
        {
            const int Arity = 12;
            var implemented = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in NativeDclNames()) implemented.Add(name);

            // 基础垫片里已经用 LISP 写死的 dcl-* 也要排除，否则后定义的包装会覆盖它们
            foreach (string name in BootstrapDclNames())
            {
                implemented.Add(name);
            }

            string parameters = string.Join(" ", BuildParameterNames(Arity));
            string arguments = string.Join(" ", BuildParameterNames(Arity));
            var builder = new StringBuilder();
            builder.AppendLine(";; ---- 官方 dcl-* 全量包装（自动生成，勿手改）----");
            builder.AppendLine(";; 未单独实现的名称统一转调 (fdcl:dcl \"族-动作\" ...)，由 DclCompatApi 分派。");
            int shimmed = 0;
            foreach (string name in OdclFunctionTable.Names)
            {
                if (implemented.Contains(name)) continue;
                string dash = "dcl-" + name;
                string underscore = "dcl_" + name.Replace('-', '_');
                builder.Append("(defun ").Append(dash).Append(" (").Append(parameters).Append(") (fdcl:dcl \"")
                       .Append(name).Append("\" ").Append(arguments).Append("))").AppendLine();
                builder.Append("(defun ").Append(underscore).Append(" (").Append(parameters).Append(") (fdcl:dcl \"")
                       .Append(name).Append("\" ").Append(arguments).Append("))").AppendLine();
                shimmed++;
            }
            builder.AppendLine(";; 共包装 " + shimmed + " 个名称（另有 " + implemented.Count + " 个由 .NET 直接实现）");
            FdclSession.Log("dcl 包装生成：" + shimmed + " 个，原生实现 " + implemented.Count + " 个");
            return builder.ToString();
        }

        /// <summary>
        /// FDCL 全量别名层：官方 530 个 `dcl-Family-Action` 每个再生成一个 `fdcl-Family-Action`。
        ///
        /// 关键点：不能简单地 `(fdcl:dcl "Family-Action" a1 … a16)` —— 那样会绕过
        /// baseline 里 26 个手写包装（如 dcl-Control-GetText）和 29 个 .NET 手写函数
        /// （参数过多会弹「参数太多」）。这里统一转发到同名 `dcl-X`，并在转发前
        /// **裁掉尾部的 nil**，用 apply 传参，长度自适应：
        ///     (fdcl-Grid-SetCellText a b c d)  →  (apply 'dcl-Grid-SetCellText '(a b c d))
        /// 这样 arity 与原版完全一致，中间显式 nil 仍然保留（只裁尾部）。
        /// </summary>
        public static string BuildFdclShims()
        {
            const int Arity = 12;
            string parameters = string.Join(" ", BuildParameterNames(Arity));
            var builder = new StringBuilder();
            builder.AppendLine(";; ---- FDCL 扩展别名：dcl-* 全覆盖的 fdcl-* 版本（自动生成，勿手改）----");
            builder.AppendLine(";; 转发到同名 dcl-*，尾部 nil 自动裁掉，参数个数与原版完全一致。");
            // 官方 530 个名字 + 兼容层额外手写的 dcl-*（如 dcl-Control-SetText，官方表里没有）
            var all = new System.Collections.Generic.SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in OdclFunctionTable.Names) all.Add(name);
            foreach (string name in NativeDclNames()) all.Add(name);
            foreach (string name in BootstrapDclNames()) all.Add(name);
            int count = 0;
            foreach (string name in all)
            {
                string target = "dcl-" + name;
                builder.Append("(defun fdcl-").Append(name).Append(" (").Append(parameters).Append(" / _fdclArgs) ")
                       .Append("(setq _fdclArgs (list ").Append(string.Join(" ", BuildParameterNames(Arity))).Append(")) ")
                       .Append("(while (and _fdclArgs (null (last _fdclArgs))) ")
                       .Append("(setq _fdclArgs (reverse (cdr (reverse _fdclArgs))))) ")
                       .Append("(apply '").Append(target).Append(" _fdclArgs))").AppendLine();
                count++;
            }
            builder.AppendLine(";; 共生成 " + count + " 个 fdcl-* 别名");
            FdclSession.Log("fdcl-* 别名生成：" + count + " 个");
            return builder.ToString();
        }

        private static string[] BuildParameterNames(int count)
        {
            var names = new string[count];
            for (int i = 0; i < count; i++) names[i] = "a" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return names;
        }

        /// <summary>用 [LispFunction("dcl-…")] 直接实现的官方名（去掉 dcl- 前缀）。</summary>
        public static string[] NativeDclNames()
        {
            var names = new System.Collections.Generic.List<string>();
            foreach (Type type in typeof(FdclExtension).Assembly.GetTypes())
            {
                MethodInfo[] methods;
                try { methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static); }
                catch { continue; }
                foreach (MethodInfo method in methods)
                {
                    foreach (object attribute in method.GetCustomAttributes(typeof(LispFunctionAttribute), false))
                    {
                        var lisp = attribute as LispFunctionAttribute;
                        if (lisp == null) continue;
                        string global = lisp.GlobalName ?? method.Name;
                        if (global.StartsWith("dcl-", StringComparison.OrdinalIgnoreCase)
                            || global.StartsWith("dcl_", StringComparison.OrdinalIgnoreCase))
                        {
                            names.Add(global.Substring(4).Replace('_', '-'));
                        }
                    }
                }
            }
            return names.ToArray();
        }

        /// <summary>读出基础垫片里已经定义的 dcl-* 名称（去掉 dcl- 前缀、下划线归一成短横）。</summary>
        public static string[] BootstrapDclNames()
        {
            var result = new System.Collections.Generic.List<string>();
            Assembly assembly = typeof(FdclExtension).Assembly;
            using (Stream stream = assembly.GetManifestResourceStream(BootstrapResource))
            {
                if (stream == null) return result.ToArray();
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    string text = reader.ReadToEnd();
                    foreach (System.Text.RegularExpressions.Match match in DclDefunRegex.Matches(text))
                    {
                        string global = match.Groups[1].Value;
                        if (global.StartsWith("dcl-", StringComparison.OrdinalIgnoreCase)
                            || global.StartsWith("dcl_", StringComparison.OrdinalIgnoreCase))
                        {
                            result.Add(global.Substring(4).Replace('_', '-'));
                        }
                    }
                }
            }
            return result.ToArray();
        }

        private static readonly System.Text.RegularExpressions.Regex DclDefunRegex =
            new System.Text.RegularExpressions.Regex(@"\(defun\s+([^\s\(\)]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static string _pendingBootstrap;

        /// <summary>NETLOAD 阶段支持路径常常写不进去，留到第一次 Idle 再补。</summary>
        private static bool _pendingPaths;

        /// <summary>尝试用 Editor.Command 立刻把垫片 load 进去；不行就返回 false 走排队。</summary>
        private static bool TryLoadSynchronously(string bootstrapPath)
        {
            try
            {
                var doc = AcApp.DocumentManager.MdiActiveDocument;
                if (doc == null) return false;
                string expr = "(load \"" + bootstrapPath.Replace("\\", "/") + "\")";
                // Editor.Command 只有 AutoCAD 有；中望/浩辰走 SendStringToExecute。
                var commandMethod = doc.Editor != null
                    ? doc.Editor.GetType().GetMethod("Command", new[] { typeof(string) })
                    : null;
                if (commandMethod != null)
                {
                    commandMethod.Invoke(doc.Editor, new object[] { expr });
                }
                else
                {
                    doc.SendStringToExecute(expr, true, false, false);
                }
                FdclSession.Log("垫片同步加载完成：" + bootstrapPath);
                return true;
            }
            catch (System.Exception ex)
            {
                FdclSession.Log("垫片同步加载不可用（改排队）：" + ex.Message);
                return false;
            }
        }

        /// <summary>NETLOAD 结束后命令行为空，第一次 Idle 时把垫片同步 load 进去，并补一次支持路径。</summary>
        private static void OnFirstIdle(object sender, EventArgs e)
        {
            try
            {
                AcApp.Idle -= OnFirstIdle;
                string path = _pendingBootstrap;
                _pendingBootstrap = null;
                if (!string.IsNullOrEmpty(path)) QueueLoad(path);

                if (_pendingPaths)
                {
                    _pendingPaths = false;
                    try
                    {
                        string result = FdclInstaller.EnsurePaths();
                        foreach (string line in result.Split('\n'))
                        {
                            if (line.Trim().Length > 0) FdclSession.Log("自启动(idle): " + line.Trim());
                        }
                        if (!FdclInstaller.PathsReady())
                            Lisp.Write("[Fdcl] 支持路径未补全（可在需要时手工 FDCLINSTALL）。");
                    }
                    catch (Exception ex) { FdclSession.Log("Idle 补路径失败：" + ex.Message); }
                }
            }
            catch (Exception ex)
            {
                // 这里以前是空 catch：Idle 里炸了没人知道。至少留条痕迹。
                try { FdclSession.Log("Idle 处理异常：" + ex.Message); } catch { }
                FdclGuard.Handle(ex, "FDCL 首次空闲");
            }
        }

        public static void QueueLoad(string bootstrapPath)
        {            var doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                FdclSession.Log("没有活动文档，垫片改为 FDCLINIT 手工加载");
                return;
            }
            string command = "(load \"" + bootstrapPath.Replace("\\", "/") + "\") ";
            try
            {
                doc.SendStringToExecute(command + "\n", true, false, false);
            }
            catch (Exception ex)
            {
                FdclSession.Log("加载垫片失败：" + ex.Message);
            }
        }

        // ---------------- 状态 ----------------

        public static int CountLispFunctions()
        {
            int count = 0;
            MethodInfo[] methods = CollectMethods();
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i].GetCustomAttributes(typeof(LispFunctionAttribute), false).Length > 0)
                    count++;
            }
            return count;
        }

        private static MethodInfo[] CollectMethods()
        {
            var list = new System.Collections.Generic.List<MethodInfo>();
            foreach (Type type in typeof(FdclExtension).Assembly.GetTypes())
            {
                try { list.AddRange(type.GetMethods(BindingFlags.Public | BindingFlags.Static)); }
                catch { }
            }
            return list.ToArray();
        }

        public static string BuildInfoText()
        {
            Assembly assembly = typeof(FdclExtension).Assembly;
            var builder = new StringBuilder();
            builder.AppendLine("=== FreePressIde.Fdcl / ODCL 兼容层 ===");
            builder.AppendLine("程序集：" + SafeLocation(assembly));
            builder.AppendLine("版本：" + assembly.GetName().Version
                               + "，目标框架 " + SafeTargetFramework() + "，x64，LISP 原语 " + CountLispFunctions() + " 个");
            builder.AppendLine("CAD：" + SafeCadVersion() + "，CLR " + Environment.Version);
            builder.AppendLine("垫片：" + BootstrapPath
                               + (File.Exists(BootstrapPath) ? "（已释放）" : "（未释放，执行 FDCLINIT）"));

            try { builder.AppendLine("自启动：").AppendLine(FdclInstaller.DetailStatus()); }
            catch (Exception ex) { builder.AppendLine("自启动：查询失败（" + ex.Message + "）"); }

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
            foreach (FdclFormHost host in FdclSession.OpenForms)
            {
                formCount++;
                builder.AppendLine("  · " + host.FullPath + "  控件 " + host.Tiles.Count + " 个");
            }
            if (formCount == 0) builder.AppendLine("  （无）");

            // 回调异常账本：一个坏按钮被停用了多少次、最近错在哪，都在这两行里。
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

        private static string SafeLocation(Assembly assembly)
        {
            try { return assembly.Location; }
            catch { return "(未知)"; }
        }

        /// <summary>真实目标框架（net48 / net8.0-windows），双目标产物靠它区分。</summary>
        internal static string SafeTargetFramework()
        {
            try
            {
                string desc = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription ?? string.Empty;
                // 参数示例：".NET 8.0.26" / ".NET Framework 4.8.9310.0"
                if (desc.StartsWith(".NET Framework", StringComparison.OrdinalIgnoreCase))
                {
                    string v = desc.Substring(".NET Framework".Length).Trim();
                    int dot = v.IndexOf('.');
                    return dot > 0 ? "net" + v.Substring(0, dot) + v.Substring(dot + 1, 1) : "net4x";
                }
                if (desc.StartsWith(".NET", StringComparison.OrdinalIgnoreCase))
                {
                    string v = desc.Substring(4).Trim();
                    int sp = v.IndexOf(' ');
                    if (sp > 0) v = v.Substring(0, sp);
                    int dot = v.IndexOf('.');
                    string major = dot > 0 ? v.Substring(0, dot) : v;
                    return "net" + major + ".0-windows";
                }
                return desc.Length > 0 ? desc : "unknown";
            }
            catch { return "unknown"; }
        }

        private static string SafeCadVersion()        {
            try { return Convert.ToString(AcApp.Version); }
            catch { return "(未知)"; }
        }

        private const string MinimalBootstrap = @"
(defun fdcl:_2s (v) (cond ((null v) nil) ((= (type v) 'STR) v) ((= (type v) 'SYM) (vl-symbol-name v)) (T (vl-prin1-to-string v))))
(defun dcl-Project-Load (file force key) (fdcl:project-load (fdcl:_2s file) (fdcl:_2s key) T))
(defun dcl-Form-Show (form) (fdcl:form-show (fdcl:_2s form)))
(defun dcl-Form-Close (form) (fdcl:form-close (fdcl:_2s form)))
";
    }
}
