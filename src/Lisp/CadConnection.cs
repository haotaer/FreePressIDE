using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using FreePress.Debugger.Core;
using Microsoft.Win32;

namespace FreePressIde.Lisp
{
    /// <summary>CAD 连接的三种状态。</summary>
    public enum CadState
    {
        /// <summary>没有 acad.exe 进程在跑。</summary>
        NotRunning = 0,
        /// <summary>CAD 在跑，但没有桥心跳 —— 说明没 NETLOAD 桥插件。</summary>
        RunningNotLoaded = 1,
        /// <summary>心跳新鲜，可以真实加载/求值。</summary>
        Connected = 2
    }

    public sealed class CadProbe
    {
        public CadState State;
        public string Detail = string.Empty;
        public int ProcessId;
        public string Version = string.Empty;
        public string ExePath = string.Empty;

        /// <summary>实例自述（"acad 24.3"），旧插件为空。</summary>
        public string Product = string.Empty;

        /// <summary>
        /// CAD 里跑的桥插件版本比 IDE 期望的旧（心跳里的协议号对不上）。
        /// .NET 程序集在 AutoCAD 进程内换不掉，只能重启 CAD 再 NETLOAD ——
        /// 不提示的话用户会一直看到旧行为（比如脚本文件名还是不可读的长串），
        /// 以为"改了没生效"。
        /// </summary>
        public bool StalePlugin;

        public bool CanRunNow { get { return State == CadState.Connected; } }
    }

    /// <summary>
    /// IDE ⇄ AutoCAD 的真实通道。
    ///
    /// 之前"点运行提示加载成功但 CAD 里什么都没有"，根因是运行走的是 IDE 进程内的
    /// <see cref="LispInterpreter"/>：文件确实被解释了，但那只活在 IDE 的沙箱里，
    /// 和 AutoCAD 一点关系都没有，所以 (command ...) / 实体操作 / 用户命令全都不会发生。
    ///
    /// 这里复用 LispDebugger 已经验证过的**文件桥**：
    ///   IDE 写 req_&lt;id&gt;.txt → CAD 侧插件（Application.Idle）取走执行 → 写 resp_&lt;id&gt;.txt
    /// 不依赖 acedInvoke，也不需要把编辑器塞进 CAD 进程。
    /// </summary>
    public static class CadConnection
    {
        /// <summary>桥插件 DLL 的名字（CAD 侧宿主）。</summary>
        public const string BridgeDllName = "FreeDebugger.dll";

        /// <summary>CAD 侧插件在注册表里登记的名字。</summary>
        private const string AppRegName = "FreePressLispBridge";

        // ------------------------------------------------------------------
        // 探测
        // ------------------------------------------------------------------

        /// <summary>看现在能不能直接往 CAD 里发东西。</summary>
        public static CadProbe Probe()
        {
            var probe = new CadProbe();

            // 1) 有明确目标就先看它；2) 没有就扫所有实例，自动接上最近活跃的那个。
            //    以前只有一个共享心跳文件，两个 CAD 同时开着会互相覆盖，
            //    结果"点在跑的那个，装进了另一个"。
            int target = LispBridge.HostProcessId;
            LispBridgeHeartbeat heartbeat = target > 0
                ? LispBridge.ReadHeartbeat(LispBridge.HostRoot(target))
                : LispBridge.ReadHeartbeat();

            if (heartbeat.Found && heartbeat.IsFresh)
            {
                probe.ProcessId = heartbeat.ProcessId;
                probe.Version = heartbeat.Version ?? string.Empty;
                probe.Product = heartbeat.Product ?? string.Empty;
                probe.State = CadState.Connected;
                probe.StalePlugin = !string.Equals(probe.Version, LispBridge.ProtocolVersion,
                    StringComparison.OrdinalIgnoreCase);
                probe.Detail = "已连接 " + (string.IsNullOrEmpty(probe.Product) ? "CAD" : probe.Product)
                    + "（进程 " + heartbeat.ProcessId
                    + "，桥版本 " + (string.IsNullOrEmpty(probe.Version) ? "?" : probe.Version) + "）。";
                if (probe.StalePlugin)
                {
                    probe.Detail += "⚠ 这个桥是旧版（IDE 期望 " + LispBridge.ProtocolVersion
                        + "）。.NET 插件在 CAD 进程里换不掉：关掉这个 CAD 重开，或改用「加载到 CAD」里的「新开实例」。";
                }
                probe.ExePath = CadLauncher.FindCadExecutable(null) ?? string.Empty;
                return probe;
            }

            List<CadHostInfo> hosts = CadHosts.DiscoverHosts();
            if (hosts.Count > 0)
            {
                // 多开时优先接协议正确的那个，避免把命令发给旧插件。
                CadHostInfo pick = hosts.Find(h => h.IsCurrentProtocol) ?? hosts[0];
                CadHosts.Use(pick);
                probe.State = CadState.Connected;
                probe.ProcessId = pick.ProcessId;
                probe.Version = pick.Protocol;
                probe.Product = pick.Product;
                probe.ExePath = pick.ExePath;
                probe.StalePlugin = !pick.IsCurrentProtocol;
                probe.Detail = "已连接 " + pick.DisplayName + "（桥版本 "
                    + (string.IsNullOrEmpty(pick.Protocol) ? "?" : pick.Protocol) + "）。"
                    + (hosts.Count > 1 ? "另有 " + (hosts.Count - 1) + " 个 CAD 实例也在跑，可在「加载到 CAD」里切换。" : string.Empty);
                return probe;
            }

            if (CadLauncher.IsCadRunning())
            {
                probe.State = CadState.RunningNotLoaded;
                probe.Detail = "CAD 在运行，但这个进程里还没有装插件（没有心跳）。"
                    + "用「加载到 CAD」可以自动 NETLOAD，不必手工敲命令。";
                probe.ExePath = CadLauncher.FindCadExecutable(null) ?? string.Empty;
                return probe;
            }

            probe.State = CadState.NotRunning;
            probe.Detail = "没有检测到运行中的 CAD。可在「加载到 CAD」里选择版本并启动。";
            probe.ExePath = CadLauncher.FindCadExecutable(null) ?? string.Empty;
            return probe;
        }

        /// <summary>
        /// 找桥插件 DLL。统一位置：IDE 目录下 cad\&lt;flavor&gt;\（随 IDE 一起发布）。
        /// 老位置（程序目录、仓库根、调试器工程输出）继续作为兜底，方便就地开发。
        /// </summary>
        public static string FindBridgeDll()
        {
            var candidates = new List<string>();
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;

            // 统一位置：跟随 IDE 发布。AutoCAD 版就在 exe 同目录，
            // 中望 / 浩辰各在自己的 cad\<flavor>\ 子目录（同名 DLL 不能混放）。
            candidates.Add(Path.Combine(baseDir, BridgeDllName));
            candidates.Add(Path.Combine(baseDir, "cad", "gstarcad", BridgeDllName));
            candidates.Add(Path.Combine(baseDir, "cad", "zwcad", BridgeDllName));
            // 旧布局兜底（cad\acad 时代）
            candidates.Add(Path.Combine(baseDir, "cad", "acad", BridgeDllName));

            // 开发时 exe 在 ...\C#.netFreePressIDE\bin\Release\net9.0-windows，DLL 在工程/仓库里；
            // 部署时 exe 在 D:\FreePressIDE（已在仓库外），桥插件随发布落在 exe 同级的 cad\<flavor>\。
            // 两种都靠"向上逐层找"兜底覆盖。
            try
            {
                var dir = new DirectoryInfo(baseDir);
                for (int depth = 0; depth < 6 && dir != null; depth++)
                {
                    candidates.Add(Path.Combine(dir.FullName, BridgeDllName));
                    candidates.Add(Path.Combine(dir.FullName, "cad", "acad", BridgeDllName));
                    candidates.Add(Path.Combine(dir.FullName, "C#net4.8LispDebugger", "bin", "Release", BridgeDllName));
                    candidates.Add(Path.Combine(dir.FullName, "C#net4.8LispDebugger", "bin", "Debug", BridgeDllName));
                    candidates.Add(Path.Combine(dir.FullName, "FreeDebugger", "bin", "Release", BridgeDllName));
                    candidates.Add(Path.Combine(dir.FullName, "FreeDebugger", "bin", "Debug", BridgeDllName));
                    dir = dir.Parent;
                }
            }
            catch
            {
                // 路径解析失败就当没找到
            }

            foreach (string path in candidates)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        return path;
                    }
                }
                catch
                {
                }
            }
            return string.Empty;
        }

        /// <summary>
        /// 发送前先确定目标：HostProcessId 为 0 时 Probe() 会自动接上唯一/最新的实例。
        /// 否则所有"已连接吗"的判断都只看旧共享目录，用户明明开着装了插件的 CAD 也会被判成未连接。
        /// </summary>
        public static void EnsureTarget()
        {
            if (LispBridge.HostProcessId > 0 && LispBridge.IsCadConnected())
            {
                return;
            }

            Probe();
        }
        /// <summary>给用户看的 NETLOAD 命令（CAD 命令行里直接粘）。</summary>
        public static string NetloadHint()
        {
            string dll = FindBridgeDll();
            if (string.IsNullOrEmpty(dll))
            {
                return "找不到 " + BridgeDllName + "，请确认它和 IDE 一起部署。";
            }
            return "(command \"_.NETLOAD\" \"" + dll.Replace("\\", "/") + "\")";
        }

        // ------------------------------------------------------------------
        // 自动加载登记（让 CAD 下次启动就自带桥）
        // ------------------------------------------------------------------

        /// <summary>
        /// 把桥 DLL 登记到注册表 Applications 下（LOADCTRLS=2：启动时加载）。
        /// 只写 HKCU，不需要管理员权限。对**已经运行**的 CAD 不生效，需要重启 CAD。
        /// </summary>
        public static bool RegisterAutoLoad(out string message)
        {
            string dll = FindBridgeDll();
            if (string.IsNullOrEmpty(dll))
            {
                message = "找不到 " + BridgeDllName + "，无法登记自动加载。";
                return false;
            }

            int written = 0;
            try
            {
                using (RegistryKey root = Registry.CurrentUser.OpenSubKey(@"Software\Autodesk\AutoCAD"))
                {
                    if (root == null)
                    {
                        message = "注册表里没有 AutoCAD 安装记录，无法登记自动加载；"
                            + "请在 CAD 命令行执行：" + NetloadHint();
                        return false;
                    }
                    foreach (string version in root.GetSubKeyNames())
                    {
                        using (RegistryKey versionKey = root.OpenSubKey(version))
                        {
                            if (versionKey == null)
                            {
                                continue;
                            }
                            foreach (string product in versionKey.GetSubKeyNames())
                            {
                                if (!product.StartsWith("ACAD", StringComparison.OrdinalIgnoreCase))
                                {
                                    continue;
                                }
                                string path = @"Software\Autodesk\AutoCAD\" + version + @"\" + product + @"\Applications\" + AppRegName;
                                using (RegistryKey app = Registry.CurrentUser.CreateSubKey(path))
                                {
                                    if (app == null)
                                    {
                                        continue;
                                    }
                                    app.SetValue("DESCRIPTION", "FreePress LISP 调试桥", RegistryValueKind.String);
                                    app.SetValue("LOADER", dll, RegistryValueKind.String);
                                    app.SetValue("LOADCTRLS", 2, RegistryValueKind.DWord);
                                    app.SetValue("MANAGED", 1, RegistryValueKind.DWord);
                                    written++;
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                message = "写自动加载注册表失败：" + ex.Message + "。可改用手工 NETLOAD：" + NetloadHint();
                return false;
            }

            if (written == 0)
            {
                message = "没有找到 AutoCAD 版本键，登记未生效；请手工执行：" + NetloadHint();
                return false;
            }

            message = "已登记自动加载（" + written + " 个 AutoCAD 版本）。"
                + "下次启动 AutoCAD 会自动加载桥插件；若 CAD 已在运行，需重启，或现在手工执行：" + NetloadHint();
            return true;
        }

        // ------------------------------------------------------------------
        // 启动
        // ------------------------------------------------------------------

        /// <summary>
        /// 启动 AutoCAD 并等待桥心跳。
        /// 返回空字符串表示成功；否则是给用户看的失败原因。
        /// </summary>
        public static string StartCadAndWait(int timeoutSeconds, Action<string> log)
        {
            string exe = CadLauncher.FindCadExecutable(null);
            if (string.IsNullOrEmpty(exe))
            {
                return "找不到 acad.exe。请先手动打开 AutoCAD，或在设置里指定 CAD 路径。";
            }

            // 先登记自动加载，这样启动后 CAD 自己会把桥挂上
            string regMessage;
            bool registered = RegisterAutoLoad(out regMessage);
            Report(log, "[CAD] " + regMessage);

            string error = CadLauncher.Launch(exe, null);
            if (!string.IsNullOrEmpty(error))
            {
                return error;
            }
            Report(log, "[CAD] 已启动 " + exe + "，等待桥心跳（最多 " + timeoutSeconds + " 秒）…");

            var watch = Stopwatch.StartNew();
            DateTime lastNotice = DateTime.MinValue;
            while (watch.Elapsed.TotalSeconds < timeoutSeconds)
            {
                if (LispBridge.IsCadConnected())
                {
                    Report(log, "[CAD] 桥已连接（用时 " + (int)watch.Elapsed.TotalSeconds + " 秒）。");
                    return string.Empty;
                }
                if (DateTime.UtcNow - lastNotice > TimeSpan.FromSeconds(10))
                {
                    lastNotice = DateTime.UtcNow;
                    if (!registered)
                    {
                        Report(log, "[CAD] 仍在等待。自动加载未登记成功，可能需要在 CAD 里手工 NETLOAD："
                            + NetloadHint());
                    }
                }
                Thread.Sleep(400);
            }

            return "等待 " + timeoutSeconds + " 秒仍未收到 CAD 心跳。"
                + (registered
                    ? "CAD 可能还在加载菜单/插件，稍后点「检查 CAD 连接」再试。"
                    : "请在 CAD 命令行执行： " + NetloadHint());
        }

        // ------------------------------------------------------------------
        // 真实执行
        // ------------------------------------------------------------------

        /// <summary>
        /// 把一个 LISP 文件交给 CAD 真实加载（等价于在 CAD 命令行执行 (load "文件")）。
        /// bodyText 非空时用编辑器里的最新内容（未保存也能跑）。
        /// </summary>
        public static bool TryLoad(string path, string bodyText, int timeoutSeconds,
            Action<string> log, out string message)
        {
            message = string.Empty;
            EnsureTarget();
            if (!LispBridge.IsCadConnected())
            {
                message = "CAD 未连接（没有心跳），没有执行。";
                return false;
            }
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                message = "文件不存在：" + path;
                return false;
            }

            try
            {
                var request = new LoadRequest
                {
                    FilePath = path,
                    Mode = LoadMode.Standard,
                    AllowSyntaxErrors = true,
                    BodyText = bodyText ?? string.Empty
                };
                bool hasBody = !string.IsNullOrEmpty(bodyText);
                string payload = LispBridge.EncodeLoadRequest(request, new UTF8Encoding(hasBody), false);

                string id = LispBridge.SubmitRequest("load", payload);
                if (string.IsNullOrEmpty(id))
                {
                    message = "写桥请求失败，请检查临时目录权限：" + LispBridge.RootDirectory;
                    return false;
                }

                bool ok;
                string response;
                if (!WaitForResponse(id, path, timeoutSeconds, log, out ok, out response))
                {
                    message = "CAD 在 " + timeoutSeconds + " 秒内没有响应（可能正在执行别的命令）。";
                    return false;
                }

                // CAD 侧回的是编码过的 LoadOutcome；解析失败就退回原始文本
                LoadOutcome outcome = null;
                try
                {
                    outcome = LispBridge.DecodeLoadOutcome(response);
                }
                catch
                {
                }

                if (outcome != null)
                {
                    message = outcome.Success
                        ? (string.IsNullOrEmpty(outcome.FriendlyMessage) ? "加载成功。" : outcome.FriendlyMessage)
                        : (string.IsNullOrEmpty(outcome.FriendlyMessage) ? "加载失败。" : outcome.FriendlyMessage)
                          + (string.IsNullOrEmpty(outcome.Suggestion) ? string.Empty : " 建议：" + outcome.Suggestion);
                    return ok && outcome.Success;
                }

                message = string.IsNullOrEmpty(response) ? (ok ? "加载成功。" : "加载失败。") : response.Trim();
                return ok;
            }
            catch (Exception ex)
            {
                message = "加载异常：" + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 在 CAD 里以调试方式执行：先把断点插成 (__freelsp_break ...) 调用，
        /// 再把插桩后的源码按顶层表单逐条求值。断点命中时 CAD 进程里会弹出暂停窗口，
        /// IDE 侧同步收到命中记录（含当前变量与调用栈）。
        /// </summary>
        /// <param name="unresolvedLines">设了断点但这一行没有可插入位置的行号（用于提示用户）。</param>
        public static bool TryDebugLoad(string path, string bodyText, IEnumerable<int> breakpointLines,
            IDictionary<int, string> conditions, int timeoutSeconds, Action<string> log,
            out string message, out List<int> unresolvedLines)
        {
            message = string.Empty;
            unresolvedLines = new List<int>();

            EnsureTarget();
            if (!LispBridge.IsCadConnected())
            {
                message = "CAD 未连接（没有心跳），没有执行。";
                return false;
            }
            if (string.IsNullOrEmpty(path))
            {
                message = "没有指定要调试的文件。";
                return false;
            }

            string text = bodyText;
            if (string.IsNullOrEmpty(text))
            {
                try
                {
                    text = File.ReadAllText(path);
                }
                catch (Exception ex)
                {
                    message = "读取源码失败：" + ex.Message;
                    return false;
                }
            }

            LispInstrumentResult instrumented;
            try
            {
                // 调试运行一律打开逐行轨迹：出错时能定位到最后执行的语句，
                // 也顺手在每个函数入口登记调用栈。
                instrumented = LispBreakpointInstrumenter.Instrument(text, path, breakpointLines, conditions, true);
            }
            catch (Exception ex)
            {
                message = "断点插桩失败：" + ex.Message;
                return false;
            }

            unresolvedLines.AddRange(instrumented.UnresolvedLines);
            Report(log, "[调试] " + Path.GetFileName(path) + "：断点 " + instrumented.InstrumentedLines.Count
                + " 处，轨迹 " + instrumented.TraceLines.Count + " 行，插桩后 "
                + instrumented.Text.Length + " 字符。");

            try
            {
                var request = new LoadRequest
                {
                    FilePath = path,
                    Mode = LoadMode.FormByForm,
                    AllowSyntaxErrors = true,
                    InstrumentedText = instrumented.Text,
                    BodyText = string.Empty,
                    BreakpointLines = new List<int>(instrumented.InstrumentedLines)
                };

                string payload = LispBridge.EncodeLoadRequest(request, new UTF8Encoding(false), false);
                string id = LispBridge.SubmitRequest("load", payload);
                if (string.IsNullOrEmpty(id))
                {
                    message = "写桥请求失败，请检查临时目录权限：" + LispBridge.RootDirectory;
                    return false;
                }

                bool ok;
                string response;
                if (!WaitForResponse(id, path, timeoutSeconds, log, out ok, out response))
                {
                    message = "CAD 在 " + timeoutSeconds + " 秒内没有响应（可能停在断点窗口或正在执行别的命令）。";
                    return false;
                }

                LoadOutcome outcome = null;
                try
                {
                    outcome = LispBridge.DecodeLoadOutcome(response);
                }
                catch
                {
                }

                if (outcome != null)
                {
                    message = outcome.Success
                        ? (string.IsNullOrEmpty(outcome.FriendlyMessage) ? "调试运行完成。" : outcome.FriendlyMessage)
                        : (string.IsNullOrEmpty(outcome.FriendlyMessage) ? "调试运行失败。" : outcome.FriendlyMessage)
                          + (string.IsNullOrEmpty(outcome.Suggestion) ? string.Empty : " 建议：" + outcome.Suggestion);
                    return ok && outcome.Success;
                }

                message = string.IsNullOrEmpty(response)
                    ? (ok ? "调试运行完成。" : "调试运行失败。")
                    : response.Trim();
                return ok;
            }
            catch (Exception ex)
            {
                message = "调试运行异常：" + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 结束 CAD 侧的调试会话：关掉断点与轨迹回调，宿主会把本次轨迹汇总回传。
        /// 没有活动会话时宿主返回说明，不影响 CAD。
        /// </summary>
        public static bool TryStopDebug(int timeoutSeconds, Action<string> log, out string message)
        {
            message = string.Empty;
            EnsureTarget();
            if (!LispBridge.IsCadConnected())
            {
                message = "CAD 未连接。";
                return false;
            }

            string id = LispBridge.SubmitRequest("stop", string.Empty);
            if (string.IsNullOrEmpty(id))
            {
                message = "写桥请求失败：" + LispBridge.RootDirectory;
                return false;
            }

            bool ok;
            string response;
            if (!WaitForResponse(id, "stop", timeoutSeconds, log, out ok, out response))
            {
                message = "CAD 没有响应（可能还停在断点窗口里）。";
                return false;
            }

            message = string.IsNullOrEmpty(response) ? (ok ? "已停止。" : "停止失败。") : response.Trim();
            return ok;
        }

        /// <summary>在 CAD 里求值一段 LISP（返回文本）。</summary>
        public static bool TryEval(string expression, int timeoutSeconds,
            Action<string> log, out string message)
        {
            message = string.Empty;
            EnsureTarget();
            if (!LispBridge.IsCadConnected())
            {
                message = "CAD 未连接（没有心跳），没有执行。";
                return false;
            }
            string id = LispBridge.SubmitRequest("eval", "expression=" + LispBridge.Escape(expression) + "\n");
            if (string.IsNullOrEmpty(id))
            {
                message = "写桥请求失败：" + LispBridge.RootDirectory;
                return false;
            }
            bool ok;
            string response;
            if (!WaitForResponse(id, "eval", timeoutSeconds, log, out ok, out response))
            {
                message = "CAD 没有响应。";
                return false;
            }

            string trimmed = (response ?? string.Empty).Trim();
            if (trimmed.StartsWith("value=", StringComparison.Ordinal))
            {
                message = LispBridge.Unescape(trimmed.Substring(6));
                return ok;
            }
            if (trimmed.StartsWith("error=", StringComparison.Ordinal))
            {
                message = LispBridge.Unescape(trimmed.Substring(6));
                return false;
            }
            message = string.IsNullOrEmpty(trimmed) ? (ok ? "(无返回值)" : "求值失败。") : trimmed;
            return ok;
        }

        /// <summary>
        /// 轮询响应文件。CAD 侧可能有模态对话框或正在执行命令，
        /// 所以超时要给得宽一些，并且每 3 秒往日志里冒个泡，避免界面看着像卡死。
        /// </summary>
        private static bool WaitForResponse(string id, string tag, int timeoutSeconds,
            Action<string> log, out bool ok, out string payload)
        {
            ok = false;
            payload = string.Empty;
            var watch = Stopwatch.StartNew();
            DateTime lastNotice = DateTime.MinValue;
            while (watch.Elapsed.TotalSeconds < timeoutSeconds)
            {
                if (LispBridge.TryReadResponse(id, out ok, out payload))
                {
                    LispBridge.DeleteFiles(id);
                    return true;
                }
                if (DateTime.UtcNow - lastNotice > TimeSpan.FromSeconds(5))
                {
                    lastNotice = DateTime.UtcNow;
                    Report(log, "[CAD] 等待 " + Path.GetFileName(tag) + " 执行结果…");
                }
                Thread.Sleep(80);
            }
            LispBridge.DeleteFiles(id);
            return false;
        }

        /// <summary>
        /// 从源码里猜入口命令：优先 <c>(defun c:XXX</c>（用户能在 CAD 命令行直接敲的那个），
        /// 其次 <c>(defun 名字</c>。只用于"运行后顺手执行一下"，猜不到就返回 null。
        /// </summary>
        public static string GuessStartupCommand(IEnumerable<string> files)
        {
            if (files == null)
            {
                return null;
            }
            string firstFunction = null;
            foreach (string file in files)
            {
                string text;
                try
                {
                    if (string.IsNullOrEmpty(file) || !File.Exists(file))
                    {
                        continue;
                    }
                    text = File.ReadAllText(file);
                }
                catch
                {
                    continue;
                }
                var match = System.Text.RegularExpressions.Regex.Match(text,
                    @"\(\s*defun\s+(c:[^\s\(\)]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    return match.Groups[1].Value;
                }
                if (firstFunction == null)
                {
                    var plain = System.Text.RegularExpressions.Regex.Match(text,
                        @"\(\s*defun\s+([^\s\(\)]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (plain.Success)
                    {
                        firstFunction = plain.Groups[1].Value;
                    }
                }
            }
            return firstFunction != null ? "(" + firstFunction + ")" : null;
        }

        private static void Report(Action<string> log, string text)
        {
            if (log != null)
            {
                try { log(text); } catch { }
            }
        }
    }
}
