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

                // ★ 关键：这一阶段绝不往命令行塞字符串。
                //   NETLOAD / 自启动（LOADCTRLS 含 2）时 AutoCAD 还没进入空闲命令上下文，
                //   SendStringToExecute 只会把 (load "…bootstrap.lsp") 写进命令行输入区、
                //   不执行 —— 用户看到的就是"启动界面停在半截命令上、光标一直闪"，
                //   而且那条半截命令还会挡住后续输入。
                //   统一推迟到第一次真正空闲的 Idle：那时命令行为空、文档就绪。
                _pendingBootstrap = bootstrap;
                FdclSession.Log("垫片已释放，等待 CAD 空闲后注入：" + bootstrap);

                Lisp.Write("[Fdcl] ODCL/DCL 兼容层已载入（" + assembly.GetName().Version + "）。"
                           + "已注册 LISP 原语 " + CountLispFunctions() + " 个；"
                           + "垫片将在 CAD 空闲时自动注入；FDCLINFO 查看状态，FDCLTEST 自检。");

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
            FdclGuard.Run("FDCLINIT", delegate
            {
                string bootstrap = WriteBootstrapFile();
                QueueLoad(bootstrap);
                Lisp.Write("[Fdcl] 垫片已重新释放并排队加载：" + bootstrap);
            });
        }

        [CommandMethod("FDCLINFO", CommandFlags.Modal)]
        public static void InfoCommand()
        {
            FdclGuard.Run("FDCLINFO", delegate
            {
                var doc = AcApp.DocumentManager.MdiActiveDocument;
                if (doc != null) doc.Editor.WriteMessage("\n" + BuildInfoText());
            });
        }

        [CommandMethod("FDCLCOM", CommandFlags.Modal)]
        public static void ComInfoCommand()
        {
            FdclGuard.Run("FDCLCOM", delegate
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
            });
        }

        [CommandMethod("FDCLCOMREG", CommandFlags.Modal)]
        public static void ComRegCommand()
        {
            FdclGuard.Run("FDCLCOMREG", delegate
            {
                bool ok = FdclAutomation.Start();
                Lisp.Write("[Fdcl] COM 自动化(重)注册 ROT：" + (ok ? "ok" : "失败")
                    + "（VBA: GetObject(, \"" + (FdclComRot.DisplayName ?? "FreePressIde.Fdcl") + "\")）");
            });
        }

        [CommandMethod("FDCLTEST", CommandFlags.Modal)]
        public static void TestCommand()
        {
            FdclGuard.Run("FDCLTEST", delegate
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
            });
        }

        /// <summary>
        /// 重新注册自启动（写 HKCU 启动组项）+ 补支持路径。DLL 换位置后执行一次即可。
        /// </summary>
        [CommandMethod("FDCLINSTALL", CommandFlags.Modal)]
        public static void InstallCommand()
        {
            FdclGuard.Run("FDCLINSTALL", delegate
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
            });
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
            FdclGuard.Run("FDCLUNINSTALL", delegate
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
            });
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
            // 整份垫片文本（基础垫片 + 自动包装 + 别名 + 注入标记）拼一次就固定了：缓存后重写只做一次文件写入
            string body = _bootstrapBody;
            if (body != null)
            {
                File.WriteAllText(target, body, new UTF8Encoding(false));
                return target;
            }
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
                    text = text + Environment.NewLine + BuildLoadMarker();
                    _bootstrapBody = text;
                    File.WriteAllText(target, text, new UTF8Encoding(false));
                }
            }
            return target;
        }

        private static volatile string _bootstrapBody;

        /// <summary>
        /// 为官方 dcl-* 函数表（884 个运行时名，覆盖官方 877 个 dcl-*）生成 LISP 包装：
        /// 未用 [LispFunction] 手写的那部分统一转调 (fdcl:dcl "族-动作" ...)，.NET 侧由 DclCompatApi 分派。
        /// Control-Get/Set&lt;Prop&gt; 属性访问器再套一层 fdcl:_g，把 ResultBuffer 外层表拆成标量，
        /// 保证 (strcat (dcl-Control-GetBackColor ...) …) / (= (dcl-Control-GetFontSize …) 12) 可用。
        /// 双注册：dcl-Family-Action 与 dcl_Family_Action。
        /// </summary>
        public static string BuildDclShims()
        {
            string cached = _dclShims;
            if (cached != null) return cached;
            lock (ShimCacheGate)
            {
                if (_dclShims == null) _dclShims = BuildDclShimsCore();
                return _dclShims;
            }
        }

        /// <summary>
        /// 垫片文本 / 名称表只取决于函数表 + 嵌入资源，跟调用时机无关：
        /// 首次生成后缓存住。之前每次写垫片文件都要重新反射 + 正则 + 拼 800 多个 defun（约 6~8ms），
        /// 而且每调一次还往 FDCL 日志里重复写一行统计。
        /// </summary>
        private static readonly object ShimCacheGate = new object();
        private static volatile string _dclShims;
        private static volatile string _fdclShims;
        private static volatile string[] _nativeDclNames;
        private static volatile string[] _bootstrapDclNames;

        private static string BuildDclShimsCore()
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
            builder.AppendLine(";; 未单独实现的名称统一转调 (fdcl:dcl \"族-动作\" ...)，由 DclCompatApi 分派；");
            builder.AppendLine(";; Control-Get/Set<Prop> 属性访问器经 fdcl:_g 拆成标量返回值。");
            int shimmed = 0;
            foreach (string name in OdclFunctionTable.Names)
            {
                if (implemented.Contains(name)) continue;
                string dash = "dcl-" + name;
                string underscore = "dcl_" + name.Replace('-', '_');
                string body;
                bool scalar;
                if (IsControlPropertyAccessor(name, out scalar) && scalar)
                {
                    body = "(fdcl:_g '(lambda () (fdcl:dcl \"" + name + "\" " + arguments + ")))";
                }
                else
                {
                    body = "(fdcl:dcl \"" + name + "\" " + arguments + ")";
                }
                builder.Append("(defun ").Append(dash).Append(" (").Append(parameters).Append(") ").Append(body).Append(")").AppendLine();
                builder.Append("(defun ").Append(underscore).Append(" (").Append(parameters).Append(") ").Append(body).Append(")").AppendLine();
                shimmed++;
            }
            builder.AppendLine(";; 共包装 " + shimmed + " 个名称（另有 " + implemented.Count + " 个由 .NET 直接实现）");
            FdclSession.Log("dcl 包装生成：" + shimmed + " 个，原生实现 " + implemented.Count + " 个");
            return builder.ToString();
        }

        /// <summary>
        /// 是否官方 Control-Get&lt;Prop&gt; / Control-Set&lt;Prop&gt; 属性访问器（含通用 GetProperty/SetProperty）。
        /// scalar=false 仅用于「Get 列表属性」：它本来就返回普通 LISP 表，
        /// 套 fdcl:_g 会把单元素列表误拆成标量。
        /// </summary>
        private static bool IsControlPropertyAccessor(string name, out bool scalar)
        {
            scalar = true;
            string prop;
            bool isGet;
            if (name.StartsWith("Control-Get", StringComparison.OrdinalIgnoreCase))
            {
                prop = name.Substring("Control-Get".Length);
                isGet = true;
            }
            else if (name.StartsWith("Control-Set", StringComparison.OrdinalIgnoreCase))
            {
                prop = name.Substring("Control-Set".Length);
                isGet = false;
            }
            else
            {
                return false;
            }
            if (!FdclControlProps.IsKnown(prop)) return false;
            if (isGet && !string.Equals(prop, "Property", StringComparison.OrdinalIgnoreCase)
                && FdclControlProps.IsListProperty(prop))
            {
                scalar = false;
            }
            return true;
        }

        /// <summary>
        /// FDCL 全量别名层：官方 884 个运行时 `dcl-Family-Action` 每个再生成一个 `fdcl-Family-Action`。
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
            string cached = _fdclShims;
            if (cached != null) return cached;
            lock (ShimCacheGate)
            {
                if (_fdclShims == null) _fdclShims = BuildFdclShimsCore();
                return _fdclShims;
            }
        }

        private static string BuildFdclShimsCore()
        {
            const int Arity = 12;
            string parameters = string.Join(" ", BuildParameterNames(Arity));
            var builder = new StringBuilder();
            builder.AppendLine(";; ---- FDCL 扩展别名：dcl-* 全覆盖的 fdcl-* 版本（自动生成，勿手改）----");
            builder.AppendLine(";; 转发到同名 dcl-*，尾部 nil 自动裁掉，参数个数与原版完全一致。");
            // 官方 884 个运行时名字（含 320 个 Control 属性访问器与 34 个顶层全局函数）+ 兼容层额外手写的 dcl-*（如 dcl-Control-SetText）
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

        /// <summary>垫片注入成功的落点文件：FDCLINFO 据此显示"注入时间"，自测也靠它判断真的执行过。</summary>
        public static string LoadedMarkerPath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FreePress");
                try { Directory.CreateDirectory(dir); } catch { }
                return Path.Combine(dir, "Fdcl.loaded");
            }
        }

        /// <summary>
        /// 追加到垫片末尾的"我确实被执行了"标记。
        /// 只写文件、只 princ，不碰任何 CAD 命令 —— 注入点已经保证命令行为空。
        /// </summary>
        private static string BuildLoadMarker()
        {
            string marker = LoadedMarkerPath.Replace("\\", "/");
            var builder = new StringBuilder();
            builder.AppendLine(";; ---- 注入标记（自动生成，勿手改）----");
            builder.AppendLine("(setq *fdcl-loaded* T)");
            builder.AppendLine("(setq _fdcl-mk (open \"" + marker + "\" \"w\"))");
            builder.AppendLine("(if _fdcl-mk (progn (write-line (strcat \"loaded \" (getvar \"ACADVER\") \" \" (getvar \"PRODUCT\")) _fdcl-mk) (close _fdcl-mk)))");
            builder.AppendLine("(setq _fdcl-mk nil)");
            builder.AppendLine("(princ \"\\n[Fdcl] 垫片就绪：dcl-* / fdcl-* 已定义（FDCLINFO 查状态）。\")");
            builder.AppendLine("(princ)");
            return builder.ToString();
        }

        private static string[] BuildParameterNames(int count)        {
            var names = new string[count];
            for (int i = 0; i < count; i++) names[i] = "a" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return names;
        }

        /// <summary>用 [LispFunction("dcl-…")] 直接实现的官方名（去掉 dcl- 前缀）。</summary>
        public static string[] NativeDclNames()
        {
            string[] cached = _nativeDclNames;
            if (cached != null) return cached;
            lock (ShimCacheGate)
            {
                if (_nativeDclNames == null) _nativeDclNames = ScanNativeDclNames();
                return _nativeDclNames;
            }
        }

        private static string[] ScanNativeDclNames()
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
            string[] cached = _bootstrapDclNames;
            if (cached != null) return cached;
            lock (ShimCacheGate)
            {
                if (_bootstrapDclNames == null) _bootstrapDclNames = ScanBootstrapDclNames();
                return _bootstrapDclNames;
            }
        }

        private static string[] ScanBootstrapDclNames()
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

        /// <summary>
        /// CAD 是否处在"可以接收命令行输入"的空闲状态。
        ///
        /// 三条都满足才算就绪：
        ///   1) Application.IsQuiescent（AutoCAD 2013+；中望/浩辰不一定有，用反射探，没有就当满足）；
        ///   2) CMDNAMES 为空 —— 还有命令在执行/挂在提示符上时，塞进去只会变成半截命令；
        ///   3) 有活动文档。
        /// </summary>
        private static bool IsIdleReady()
        {
            try
            {
                PropertyInfo q = typeof(AcApp).GetProperty("IsQuiescent",
                    BindingFlags.Public | BindingFlags.Static);
                if (q != null)
                {
                    object v = q.GetValue(null, null);
                    if (v is bool && !(bool)v) return false;
                }
            }
            catch
            {
                // 平台没这个属性：继续用后两条判断
            }

            try
            {
                object names = AcApp.GetSystemVariable("CMDNAMES");
                string text = names == null ? string.Empty : Convert.ToString(names);
                if (!string.IsNullOrEmpty(text)) return false;
            }
            catch
            {
                // 中望/浩辰取不到就当没命令在执行
            }

            try
            {
                return AcApp.DocumentManager.MdiActiveDocument != null;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 把 (load "…") 提交给命令行。只在空闲 Idle 里调用：
        /// 提交后 AutoCAD 会立刻执行，命令行为空，不会残留半截命令。
        /// </summary>
        private static bool SubmitBootstrap(string bootstrapPath)
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                return false;
            }

            string expr = "(load \"" + bootstrapPath.Replace("\\", "/") + "\") ";
            doc.SendStringToExecute(expr + "\n", true, false, false);
            FdclSession.Log("垫片已提交（空闲上下文）：" + bootstrapPath);
            return true;
        }

        /// <summary>垫片注入尝试次数：空闲状态一直等不到就放弃，并提示手工 FDCLINIT。</summary>
        private static int _idleTries;

        /// <summary>
        /// 第一次 Idle：命令行为空、CAD 空闲，这里才是安全的注入点。
        /// 没就绪就继续挂 Idle 等下一次（Idle 每秒会触发多次，不会卡住 CAD）。
        /// </summary>
        private static void OnFirstIdle(object sender, EventArgs e)
        {
            try
            {
                bool pending = false;

                string path = _pendingBootstrap;
                if (!string.IsNullOrEmpty(path))
                {
                    if (IsIdleReady())
                    {
                        _pendingBootstrap = null;
                        if (!SubmitBootstrap(path))
                        {
                            // 没有文档（启动组里 CAD 还停在开始页）→ 继续等下一个 Idle
                            _pendingBootstrap = path;
                            pending = true;
                        }
                        else
                        {
                            _idleTries = 0;
                        }
                    }
                    else
                    {
                        pending = true;
                    }

                    if (pending && ++_idleTries > 240)
                    {
                        // 约 2～10 秒都等不到空闲（极少见：有模态框一直开着）
                        _pendingBootstrap = null;
                        _idleTries = 0;
                        FdclSession.Log("等待空闲超时，垫片改为手工加载（命令 FDCLINIT）");
                        try { Lisp.Write("[Fdcl] 垫片未自动注入，请执行 FDCLINIT。"); } catch { }
                        pending = false;
                    }
                }

                if (_pendingPaths)
                {
                    _pendingPaths = false;
                    try
                    {
                        FdclInstaller.ClearHeadlessVerdict();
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

                if (!pending)
                {
                    AcApp.Idle -= OnFirstIdle;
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

        // 文本主体由 CAD 无关的 FdclInfoText 拼装：CAD 接口类自身一加载就要解析
        // accoremgd/acdbmgd，纯 .NET 宿主（NX / 控制台 / C# 门面）碰不得。
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static string BuildInfoText()
        {
            return FdclInfoText.Build(SafeCadVersion(), CountLispFunctions);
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

        // 禁止内联：一旦被内联进调用方，JIT 调用方时就要解析 accoremgd，没装 AutoCAD 的进程（NX / 控制台）直接崩
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static string SafeCadVersion()
        {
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
