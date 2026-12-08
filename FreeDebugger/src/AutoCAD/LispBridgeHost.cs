using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using FreePress.Debugger.Core;

namespace FreePress.Debugger.AutoCAD
{
    /// <summary>
    /// CAD 侧的桥实现：在 AcApp.Idle 里写心跳、取请求、执行 LISP、写响应。
    ///
    /// 这样“编辑器 → CAD”就不再依赖 acedInvoke，也不需要把编辑器绑在 CAD 窗口上：
    /// 独立编辑器同样通过文件桥和 CAD 交互。
    /// </summary>
    public static class LispBridgeHost
    {
        private static bool _started;
        private static DateTime _lastHeartbeat = DateTime.MinValue;

        /// <summary>
        /// 每个文档各自装过的 *error* 监视时间。
        /// AutoLISP 的命名空间是**按文档**隔离的：在一张图纸里 setq 的 *error*
        /// 换到另一张图纸就看不到。所以插件加载后必须逐个文档各装一次，
        /// 否则只有当前那张图纸能捕获运行期错误。
        /// </summary>
        private static readonly Dictionary<Document, DateTime> _monitorDocs =
            new Dictionary<Document, DateTime>();

        /// <summary>这个时间点之前装过监视的文档都算过期（刚加载过脚本，*error* 可能被覆盖）。</summary>
        private static DateTime _monitorDirtySince = DateTime.MinValue;

        /// <summary>上一次尝试安装的时间，用于限速（CAD 忙时每个空闲周期都发命令会卡）。</summary>
        private static DateTime _lastMonitorAttempt = DateTime.MinValue;

        /// <summary>最近一次通过编辑器加载的源文件，运行期错误会带上它。</summary>
        private static string _lastLoadFile = string.Empty;

        /// <summary>由 LispIdeCommands.InstallHost() 调用，只启动一次。</summary>
        public static void Start()
        {
            if (_started)
            {
                return;
            }

            try
            {
                // 每个 CAD 进程用自己的桥目录：多开（不同版本、两份同名实例）时
                // 请求不会被别的进程领走。旧版共享目录不再写入。
                LispBridge.HostProcessId = Process.GetCurrentProcess().Id;
                AcApp.Idle += OnIdle;
                _started = true;
                LispBridge.WriteHeartbeat(DescribeProduct());
                _lastHeartbeat = DateTime.UtcNow;
                LispBridge.CleanupOldFiles();
            }
            catch (Exception)
            {
                _started = false;
            }
        }

        /// <summary>产品自述，写进心跳，让 IDE 在多实例里能认出这一份是哪个 CAD。</summary>
        private static string DescribeProduct()
        {
            string name = Process.GetCurrentProcess().ProcessName;
            try
            {
                Version version = AcApp.Version;
                if (version != null)
                {
                    return name + " " + version.Major.ToString(CultureInfo.InvariantCulture)
                        + "." + version.Minor.ToString(CultureInfo.InvariantCulture);
                }
            }
            catch (Exception)
            {
                // 某些版本读不到版本号，退回进程名。
            }
            return name;
        }

        public static void Stop()
        {
            if (!_started)
            {
                return;
            }

            try
            {
                AcApp.Idle -= OnIdle;
            }
            catch (Exception)
            {
                // CAD 退出过程中解绑失败可以忽略。
            }
            _started = false;
        }

        private static void OnIdle(object sender, EventArgs e)
        {
            try
            {
                if ((DateTime.UtcNow - _lastHeartbeat).TotalSeconds >= 2)
                {
                    LispBridge.WriteHeartbeat(DescribeProduct());
                    _lastHeartbeat = DateTime.UtcNow;
                }

                // 用户脚本可能自己重定义 *error*，所以定期重装一次链式监视器。
                EnsureRuntimeErrorMonitor();
                ProcessOneRequest();
            }
            catch (Exception)
            {
                // 空闲回调里任何异常都不能冒到 CAD，否则会打断用户操作。
            }
        }

        private static void ProcessOneRequest()
        {
            string id;
            string kind;
            string payload;
            if (!LispBridge.TryDequeueRequest(out id, out kind, out payload))
            {
                return;
            }

            // 先删请求再处理：处理期间用户再点一次会生成新 id，不会被当成重复请求。
            LispBridge.DeleteRequest(id);

            try
            {
                switch ((kind ?? string.Empty).ToLowerInvariant())
                {
                    case "ping":
                        LispBridge.WriteResponse(id, true, "value=pong");
                        break;
                    case "load":
                        HandleLoad(id, payload);
                        // 加载的脚本可能重新定义了 *error*：把"装过"的时间线推后，
                        // 下一轮空闲会给所有文档再包装一层（包装是幂等的）。
                        _monitorDirtySince = DateTime.UtcNow;
                        _lastMonitorAttempt = DateTime.MinValue;
                        break;
                    case "eval":
                        HandleEval(id, payload);
                        break;
                    case "compile":
                        HandleCompile(id, payload);
                        break;
                    case "vlx":
                        HandleVlx(id, payload);
                        break;
                    case "stop":
                        HandleStop(id);
                        break;
                    case "debug":
                        HandleDebug(id, payload);
                        break;
                    case "locals":
                        HandleLocals(id, payload);
                        break;
                    case "stack":
                        HandleStack(id, payload);
                        break;
                    case "interpreter":
                        HandleInterpreter(id, payload);
                        break;
                    default:
                        LispBridge.WriteResponse(id, false, "未知请求类型：" + kind);
                        break;
                }
            }
            catch (Exception ex)
            {
                LispBridge.WriteResponse(id, false, "处理请求时异常：" + ex.Message);
            }
        }

        /// <summary>
        /// *error* 链式监视：AutoLISP 只有 *error* 能拿到“参数类型错误: stringp nil”这类
        /// 完整运行期错误消息，vl-catch-all-apply 只覆盖加载期代码。
        ///
        /// 做法是保存用户原有的 *error*，替换成先上报、再转调原处理器的包装函数；
        /// 用户脚本重新定义 *error* 后（例如加载 FreePress.lsp），这里会再包装一层。
        ///
        /// 关键点：AutoLISP 的命名空间按**文档**隔离，*error* 也是每个文档各有一份。
        /// 所以这里逐个文档装（Document.SendStringToExecute 打到各自的上下文），
        /// 新开/切换的图纸会被下一轮空闲自动补装 —— 一次 NETLOAD 之后，
        /// 同一个 CAD 进程里所有图纸都能捕到错误。
        /// </summary>
        private static void EnsureRuntimeErrorMonitor()
        {
            // 用户正在执行命令时绝不能往命令行塞 LISP，否则会打断当前命令。
            if (!IsCommandIdle())
            {
                return;
            }

            // 限速：每个空闲周期最多处理一个文档，避免一次打开十张图时刷屏。
            if ((DateTime.UtcNow - _lastMonitorAttempt).TotalSeconds < 2)
            {
                return;
            }

            Document target = FindDocumentNeedingMonitor();
            if (target == null)
            {
                return;
            }

            _lastMonitorAttempt = DateTime.UtcNow;
            try
            {
                target.SendStringToExecute(BuildMonitorCommand(_lastLoadFile), true, false, false);
                _monitorDocs[target] = DateTime.UtcNow;
            }
            catch (Exception)
            {
                // 文档正在关闭/未激活时可能拒绝发送，下一轮再试。
            }
        }

        /// <summary>找一个还没装、装过但已过期、或者刚被脚本覆盖过的文档。</summary>
        private static Document FindDocumentNeedingMonitor()
        {
            try
            {
                var documents = AcApp.DocumentManager;
                if (documents == null)
                {
                    return null;
                }

                DateTime now = DateTime.UtcNow;
                foreach (Document document in documents)
                {
                    if (document == null)
                    {
                        continue;
                    }

                    DateTime installed;
                    if (!_monitorDocs.TryGetValue(document, out installed))
                    {
                        return document;
                    }
                    if (installed < _monitorDirtySince)
                    {
                        return document;
                    }
                    if ((now - installed).TotalSeconds > 300)
                    {
                        return document;
                    }
                }
            }
            catch (Exception)
            {
                // 文档集合不可用时放弃本轮。
            }
            return null;
        }

        /// <summary>CMDACTIVE 为 0 表示没有正在执行的命令，可以安全地发送 LISP。</summary>
        private static bool IsCommandIdle()
        {
            try
            {
                object value = AcApp.GetSystemVariable("CMDACTIVE");
                if (value == null)
                {
                    return true;
                }

                int flag;
                if (int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out flag))
                {
                    return flag == 0;
                }
            }
            catch (Exception)
            {
                // 取不到就当作空闲，不能因为读不到变量而永久放弃监视。
            }
            return true;
        }

        /// <summary>
        /// 生成监视脚本（**单行**，供 Document.SendStringToExecute 用：
        /// 那个接口按命令行输入解析，多行会被拆成多条命令）。
        /// 带上最近加载的文件和当前命令名，让运行期错误至少能指出
        /// “哪个文件、哪个命令、什么错误”。
        /// </summary>
        private static string BuildMonitorCommand(string lastFile)
        {
            return "(progn\n"
                + "  (setq __fp_f (open " + LispScriptRunner.ToLispString(LispBridgePaths.ResultPath("errmon")) + " \"w\"))\n"
                + "  (defun Free_fp_RuntimeErrorMonitor (msg / r cmd)\n"
                + "    (setq cmd (vl-catch-all-apply 'getvar (list \"CMDNAMES\")))\n"
                + "    (if (vl-catch-all-error-p cmd) (setq cmd \"\"))\n"
                + "    (setq r (vl-catch-all-apply 'Free_LspRuntimeError\n"
                + "              (list (if msg msg \"AutoLISP 运行期错误\")\n"
                + "                    (if Free_fp_LastFile Free_fp_LastFile \"\")\n"
                + "                    0\n"
                + "                    (if cmd cmd \"\"))))\n"
                + "    (if (vl-catch-all-error-p r)\n"
                + "      (princ (strcat \"\\n[FreeDebugger] 运行期错误: \" (if msg msg \"\"))))\n"
                + "    (if Free_fp_UserError (Free_fp_UserError msg))\n"
                + "    (princ))\n"
                + "  (setq Free_fp_LastFile " + LispScriptRunner.ToLispString(lastFile ?? string.Empty) + ")\n"
                + "  (if (not (eq *error* 'Free_fp_RuntimeErrorMonitor))\n"
                + "    (setq Free_fp_UserError *error*))\n"
                + "  (setq *error* Free_fp_RuntimeErrorMonitor)\n"
                + "  (write-line \"OK|monitor\" __fp_f)\n"
                + "  (close __fp_f)\n"
                + "  (princ))\n";
        }

        // ------------------------------------------------------------------
        // 加载
        // ------------------------------------------------------------------

        private static void HandleLoad(string id, string payload)
        {
            LispBridge.LoadRequestPayload request = LispBridge.DecodeLoadRequest(payload);
            LoadOutcome outcome = new LoadOutcome();
            outcome.FilePath = request.FilePath ?? string.Empty;
            outcome.Mode = request.FormByForm ? LoadMode.FormByForm : LoadMode.Standard;

            if (string.IsNullOrEmpty(request.FilePath) && !request.HasBody)
            {
                outcome.FriendlyMessage = "源文件路径为空。";
                RespondLoad(id, outcome);
                return;
            }

            bool isText = request.FilePath.EndsWith(".lsp", StringComparison.OrdinalIgnoreCase)
                || request.FilePath.EndsWith(".lisp", StringComparison.OrdinalIgnoreCase)
                || request.FilePath.EndsWith(".mnl", StringComparison.OrdinalIgnoreCase)
                || request.HasBody;

            // 逐表单 + 带正文 = 编辑器发来的调试运行（正文已插桩）。
            // 这类请求必须打开断点与执行轨迹运行时，否则断点永远不会暂停、变量值也记录不到。
            bool debug = request.FormByForm && request.HasBody;

            if (!request.HasBody && !File.Exists(request.FilePath))
            {
                outcome.FriendlyMessage = "源文件不存在：" + request.FilePath;
                RespondLoad(id, outcome);
                return;
            }

            // 编辑器有未保存改动时，正文通过桥传过来。
            // 不再把它写成临时源码文件：AutoLISP 的 (load) 只认文件路径，
            // 但在内存里按顶层表单逐条求值等价于 load，且失败表单的行号直接来自解析树。
            _lastLoadFile = request.FilePath ?? string.Empty;
            LispCheckResult check = WarnSyntaxProblems(request, outcome);
            AddCommandHint(check, outcome);

            if (isText && (request.HasBody || request.FormByForm))
            {
                outcome.Notes.Add(request.HasBody
                    ? "使用编辑器当前内容在内存中逐表单执行（不写临时源码文件，原文件未被修改）。"
                    : "逐表单执行：按顺序求值每个顶层表单，错误行是该表单的起始行。");

                if (debug)
                {
                    // 打开断点与执行轨迹运行时：函数体内的断点在后续命令执行时同样会命中，
                    // 每一行语句的变量值都会被记录。会话保持到“停止调试”或下一次普通加载。
                    LispIdeCommands.BeginDebugSession();
                    outcome.Notes.Add("调试会话已开启：断点会暂停，执行轨迹记录每行的变量值。"
                        + "停止调试后轨迹会写入“调试”面板并保存为文件。");
                }
                else
                {
                    LispIdeCommands.EndDebugSession(true);
                }

                try
                {
                    RunFormByForm(id, request, outcome);
                }
                finally
                {
                    if (debug)
                    {
                        // 加载期执行过的顶层表单先上报，命令运行期的轨迹在停止调试时统一上报。
                        LispIdeCommands.FlushTrace(false);
                    }
                }

                RespondLoad(id, outcome);
                return;
            }

            if (request.FormByForm && !isText)
            {
                outcome.Mode = LoadMode.Standard;
                outcome.Notes.Add("FAS/VLX 不支持逐表单调试，已自动改用标准 load。");
            }

            // 标准加载（非调试）：结束可能还在进行的调试会话，避免插桩代码继续触发暂停。
            LispIdeCommands.EndDebugSession(true);
            RunStandardLoad(id, request.FilePath, request, outcome, isText);
            RespondLoad(id, outcome);
        }

        /// <summary>
        /// 加载前做一次本地语法检查：括号不平衡、defun 被吞进上一个函数体等问题
        /// 在 AutoLISP 里可能完全不报错，必须在 CAD 命令行也给出提示。
        /// </summary>
        private static LispCheckResult WarnSyntaxProblems(LispBridge.LoadRequestPayload request, LoadOutcome outcome)
        {
            string text = request.Body;
            if (string.IsNullOrEmpty(text))
            {
                if (string.IsNullOrEmpty(request.FilePath) || !File.Exists(request.FilePath))
                {
                    return null;
                }

                try
                {
                    text = TextFileReader.Read(request.FilePath).Text;
                }
                catch (Exception)
                {
                    return null;
                }
            }

            LispCheckResult check;
            try
            {
                check = LispSyntaxChecker.Check(text);
            }
            catch (Exception)
            {
                return null;
            }

            if (check == null || check.ErrorCount == 0)
            {
                return check;
            }

            LispDiagnostic first = null;
            for (int i = 0; i < check.Diagnostics.Count; i++)
            {
                LispDiagnostic diagnostic = check.Diagnostics[i];
                if (diagnostic.Severity != DiagnosticSeverity.Error)
                {
                    continue;
                }
                if (first == null || diagnostic.Line < first.Line)
                {
                    first = diagnostic;
                }
            }

            string message = "语法检查发现 " + check.ErrorCount.ToString(CultureInfo.InvariantCulture) + " 个错误";
            if (first != null)
            {
                message += "，第一处第 " + first.Line.ToString(CultureInfo.InvariantCulture)
                    + " 行第 " + first.Column.ToString(CultureInfo.InvariantCulture) + " 列："
                    + (first.Message ?? string.Empty);
            }
            outcome.Notes.Add(message);
            WriteCommandLine("[FreeDebugger] " + message);
            return check;
        }

        /// <summary>
        /// 加载完成后列出文件里定义的 c: 命令，告诉用户接下来在命令行执行哪条命令；
        /// 命令运行期的错误会由 *error* 监视器自动回报到编辑器。
        /// </summary>
        private static void AddCommandHint(LispCheckResult check, LoadOutcome outcome)
        {
            if (check == null || outcome == null)
            {
                return;
            }

            List<string> commands = new List<string>();
            for (int i = 0; i < check.Functions.Count; i++)
            {
                LispFunctionInfo function = check.Functions[i];
                if (function != null && function.IsCommand && !string.IsNullOrEmpty(function.Name))
                {
                    commands.Add(function.Name);
                }
            }

            if (commands.Count == 0)
            {
                outcome.Notes.Add("本文件没有定义 c: 命令；可在 CAD 命令行用 (函数名) 调用，运行期错误会自动回报。");
                return;
            }

            outcome.Notes.Add("已定义命令：" + string.Join("、", commands.ToArray())
                + "。在 CAD 命令行执行这些命令，运行期错误（参数类型错误、未定义函数、取消等）会自动回报到本窗口。");
        }

        /// <summary>写一行到 CAD 命令行；失败不影响加载流程。</summary>
        private static void WriteCommandLine(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }

            try
            {
                Document document = AcApp.DocumentManager.MdiActiveDocument;
                if (document != null)
                {
                    document.Editor.WriteMessage("\n" + message + "\n");
                }
            }
            catch (Exception)
            {
                // 命令行写入失败（无文档 / CAD 正在退出）时忽略。
            }
        }

        /// <summary>
        /// 停止调试（独立编辑器通过文件桥发来的请求）：关闭断点与轨迹回调，
        /// 把本次运行记录汇总到编辑器“调试”面板，并导出完整轨迹文件。
        /// </summary>
        private static void HandleStop(string id)
        {
            LispInterpreter.Current.EndSession();
            int hits = LispBreakpointRuntime.HitCount;
            int traces = LispBreakpointRuntime.TraceCount;
            LispIdeCommands.EndDebugSession(true);
            LispBridge.WriteResponse(id, true,
                "已停止调试：命中 " + hits.ToString(CultureInfo.InvariantCulture) + " 次，记录执行轨迹 "
                + traces.ToString(CultureInfo.InvariantCulture) + " 条。");
        }

        /// <summary>
        /// 处理来自 IDE 调试控制条的 debug 请求（单步/暂停/继续）。
        /// 单步依赖插桩轨迹回调：置 StepRequested 后，下一条可暂停语句会再次暂停。
        /// </summary>
        private static void HandleDebug(string id, string payload)
        {
            string action = (payload ?? string.Empty).Trim();

            // 自研求值器会话优先：真正控流（单步/暂停/继续）。
            if (LispInterpreter.Current.SessionActive)
            {
                string act = action.ToLowerInvariant();
                switch (act)
                {
                    case "pause":
                        LispInterpreter.Current.RequestPause();
                        LispBridge.WriteResponse(id, true, "已请求求值器暂停（将在下一条语句处停下）。");
                        break;
                    case "continue":
                        LispInterpreter.Current.RequestContinue();
                        LispBridge.WriteResponse(id, true, "求值器继续执行。");
                        break;
                    case "stepinto":
                    case "stepover":
                    case "stepout":
                        LispInterpreter.Current.RequestStep();
                        LispBridge.WriteResponse(id, true, "求值器单步（" + action + "）：将在下一条语句处暂停。");
                        break;
                    default:
                        LispBridge.WriteResponse(id, false, "未知 debug 动作：" + action);
                        break;
                }
                return;
            }

            if (action.Length == 0)
            {
                LispBridge.WriteResponse(id, false, "debug 动作为空：stepInto / stepOver / stepOut / pause / continue。");
                return;
            }
            if (!LispBreakpointRuntime.Enabled)
            {
                LispBridge.WriteResponse(id, false, "当前没有活动的调试会话。请先在编辑器里以调试模式运行。");
                return;
            }

            switch (action.ToLowerInvariant())
            {
                case "pause":
                    LispBreakpointRuntime.StepRequested = true;
                    LispBridge.WriteResponse(id, true, "已请求暂停：将在下一条可暂停语句处停下。");
                    break;
                case "continue":
                    LispBreakpointRuntime.StepRequested = false;
                    LispBridge.WriteResponse(id, true, "继续执行。");
                    break;
                case "stepinto":
                case "stepover":
                case "stepout":
                    LispBreakpointRuntime.StepRequested = true;
                    LispBridge.WriteResponse(id, true, "单步（" + action + "）：将在下一条语句处暂停。");
                    break;
                default:
                    LispBridge.WriteResponse(id, false, "未知 debug 动作：" + action);
                    break;
            }
        }

        /// <summary>返回当前调试帧的局部变量快照（每行 变量名 = 值）。优先取自研求值器。</summary>
        private static void HandleLocals(string id, string payload)
        {
            // 自研求值器会话优先：真实帧的局部变量。
            if (LispInterpreter.Current.SessionActive)
            {
                var interpVars = LispInterpreter.Current.GetLocals();
                StringBuilder sbI = new StringBuilder();
                for (int i = 0; i < interpVars.Count; i++)
                {
                    sbI.Append(interpVars[i].Name).Append(" = ").Append(interpVars[i].Value).Append('\n');
                }
                if (interpVars.Count == 0)
                {
                    sbI.Append("（当前帧无局部变量）");
                }
                LispBridge.WriteResponse(id, true, sbI.ToString());
                return;
            }

            if (!LispBreakpointRuntime.Enabled)
            {
                LispBridge.WriteResponse(id, true, "没有活动的调试会话。");
                return;
            }
            List<LispVariable> variables = LispBreakpointRuntime.LastTraceVariables
                ?? new List<LispVariable>();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < variables.Count; i++)
            {
                sb.Append(variables[i].Name).Append(" = ").Append(variables[i].Value).Append('\n');
            }
            if (variables.Count == 0)
            {
                sb.Append("（当前帧无局部变量）");
            }
            LispBridge.WriteResponse(id, true, sb.ToString());
        }

        /// <summary>
        /// 返回调用栈帧（每行 路径:行号）。内置 AutoLISP 解释器不暴露调用栈，
        /// 这里返回最近一次执行位置；使用自研求值器（路线 A）调试时返回真实帧栈。
        /// </summary>
        private static void HandleStack(string id, string payload)
        {
            // 自研求值器会话优先：真实调用栈。
            if (LispInterpreter.Current.SessionActive)
            {
                List<string> frames = LispInterpreter.Current.GetStack();
                StringBuilder sbI = new StringBuilder();
                for (int i = 0; i < frames.Count; i++)
                {
                    sbI.AppendLine(frames[i]);
                }
                if (frames.Count == 0)
                {
                    sbI.Append("（求值器调用栈为空）");
                }
                LispBridge.WriteResponse(id, true, sbI.ToString());
                return;
            }

            if (!LispBreakpointRuntime.Enabled)
            {
                LispBridge.WriteResponse(id, true, "没有活动的调试会话。");
                return;
            }
            StringBuilder sb = new StringBuilder();
            if (LispBreakpointRuntime.LastTraceFile.Length > 0)
            {
                sb.Append(LispBreakpointRuntime.LastTraceFile).Append(':')
                    .Append(LispBreakpointRuntime.LastTraceLine.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }
            else if (LispBreakpointRuntime.LastHitFile.Length > 0)
            {
                sb.Append(LispBreakpointRuntime.LastHitFile).Append(':')
                    .Append(LispBreakpointRuntime.LastHitLine.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }
            else
            {
                sb.Append("（尚无执行位置；内置解释器不提供调用栈，调试请在编辑器以“调试运行”模式执行插桩后的代码）");
            }
            LispBridge.WriteResponse(id, true, sb.ToString());
        }

        /// <summary>
        /// 用自研求值器执行一段 AutoLISP 源码（路线 A：真正可控的逐句调试）。
        /// payload 格式：text=&lt;源码&gt;&amp;file=&lt;路径&gt;&amp;break=&lt;断点行,逗号分隔&gt;
        /// </summary>
        private static void HandleInterpreter(string id, string payload)
        {
            string text = LispBridge.Unescape(ExtractParam(payload, "text"));
            string file = LispBridge.Unescape(ExtractParam(payload, "file"));
            string breakParam = ExtractParam(payload, "break");

            if (string.IsNullOrEmpty(text))
            {
                LispBridge.WriteResponse(id, false, "interpreter 执行文本为空。");
                return;
            }

            LispInterpreter interp = LispInterpreter.Current;
            interp.BeginSession(file ?? string.Empty);

            List<int> lines = new List<int>();
            if (!string.IsNullOrEmpty(breakParam))
            {
                string[] parts = breakParam.Split(new char[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    int line;
                    if (int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out line) && line > 0)
                    {
                        lines.Add(line);
                    }
                }
            }
            interp.SetBreakLines(lines);
            interp.PauseHandler = LispIdeCommands.OnInterpreterBreak;

            string result;
            try
            {
                result = interp.ExecuteText(text, file);
            }
            catch (Exception ex)
            {
                result = "错误: " + ex.Message;
            }

            LispBridge.WriteResponse(id, true, "value=" + LispBridge.Escape(result));
        }

        /// <summary>从 payload 的 name=value 对中取指定参数值（值内不包含 & 与换行）。</summary>
        private static string ExtractParam(string payload, string name)
        {
            if (string.IsNullOrEmpty(payload))
            {
                return string.Empty;
            }
            string prefix = name + "=";
            string[] pairs = payload.Split(new char[] { '&' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < pairs.Length; i++)
            {
                if (pairs[i].StartsWith(prefix, StringComparison.Ordinal))
                {
                    return pairs[i].Substring(prefix.Length).Trim();
                }
            }
            return string.Empty;
        }

        /// <summary>回写加载结果，并把失败原因同步写到 CAD 命令行。</summary>
        private static void RespondLoad(string id, LoadOutcome outcome)
        {
            if (outcome != null && !outcome.Success)
            {
                string message = "[FreeDebugger] 加载失败："
                    + (string.IsNullOrEmpty(outcome.FriendlyMessage) ? "未知错误" : outcome.FriendlyMessage);
                if (outcome.Line.HasValue && outcome.Line.Value > 0)
                {
                    message += "（第 " + outcome.Line.Value.ToString(CultureInfo.InvariantCulture) + " 行）";
                }
                WriteCommandLine(message);
            }

            LispBridge.WriteResponse(id, true, LispBridge.EncodeLoadOutcome(outcome));
        }

        private static void RunStandardLoad(string id, string sourcePath, LispBridge.LoadRequestPayload request,
            LoadOutcome outcome, bool isText)
        {
            outcome.Notes.Add("使用标准 (load ...) 加载（脚本方式，不依赖 acedInvoke）。");

            string loadPath = sourcePath;
            bool temporary = false;
            if (isText)
            {
                try
                {
                    TextFileContent content = TextFileReader.Read(sourcePath);
                    string note;
                    loadPath = LispEncodingAdapter.PrepareForLoad(sourcePath, content, out temporary, out note);
                    if (!string.IsNullOrEmpty(note))
                    {
                        outcome.Notes.Add(note);
                    }
                    if (temporary)
                    {
                        outcome.Notes.Add("本次加载使用编码转换后的临时副本（行号与原文件一致）：" + loadPath);
                    }
                }
                catch (Exception ex)
                {
                    outcome.Notes.Add("编码检查失败，按原文件加载：" + ex.Message);
                    loadPath = sourcePath;
                    temporary = false;
                }
            }

            string script = "(progn (setq __fp_f (open " + LispScriptRunner.ToLispString(LispBridge.ResultPath(id))
                + " \"w\")) (setq __fp_r (vl-catch-all-apply (function (lambda () (load "
                + LispScriptRunner.ToLispString(loadPath) + "))) '()))"
                + " (if (vl-catch-all-error-p __fp_r)"
                + " (write-line (strcat \"ERR|\" (vl-catch-all-error-message __fp_r)) __fp_f)"
                + " (progn (setq __fp_t (vl-catch-all-apply (function (lambda (v) (vl-prin1-to-string v))) (list __fp_r)))"
                + " (if (vl-catch-all-error-p __fp_t) (setq __fp_t \"done\"))"
                + " (write-line (strcat \"OK|\" __fp_t) __fp_f)))"
                + " (close __fp_f))";

            LispScriptRunner.ScriptResult result = LispScriptRunner.Execute(
                id, script, LispScriptRunner.CadScriptEncoding(), Path.GetFileName(loadPath));

            // 异步排队时命令还没执行，临时副本必须留着，否则 (load ...) 会找不到文件。
            if (temporary && !result.Deferred)
            {
                try
                {
                    File.Delete(loadPath);
                }
                catch (Exception)
                {
                    // 临时文件删除失败不影响结果。
                }
            }

            if (result.Ok)
            {
                outcome.Success = true;
                outcome.LastValue = TextUtil.Truncate(result.Message, 800);
                outcome.FriendlyMessage = "AutoLISP load 执行成功。";
                return;
            }

            outcome.Success = false;
            outcome.RawMessage = result.Message;
            ErrorExplanation explanation = LispErrorExplainer.Explain(result.Message);
            outcome.FriendlyMessage = explanation.FriendlyMessage;
            outcome.Suggestion = explanation.Suggestion;

            // 括号不匹配这类语法错误，AutoLISP 只会回一句 malformed list，
            // 不带行号。用本地检查器定位到具体行，编辑器才能跳到准确位置。
            TryLocateSyntaxError(sourcePath, outcome);
        }

        /// <summary>加载失败后，用本地语法检查器找出第一个错误的行号。</summary>
        private static void TryLocateSyntaxError(string sourcePath, LoadOutcome outcome)
        {
            if (outcome.Line.HasValue || string.IsNullOrEmpty(sourcePath))
            {
                return;
            }

            try
            {
                TextFileContent content = TextFileReader.Read(sourcePath);
                LispCheckResult check = LispSyntaxChecker.Check(content.Text);
                for (int i = 0; i < check.Diagnostics.Count; i++)
                {
                    LispDiagnostic diagnostic = check.Diagnostics[i];
                    if (diagnostic.Severity != DiagnosticSeverity.Error)
                    {
                        continue;
                    }

                    outcome.Line = diagnostic.Line;
                    outcome.Column = diagnostic.Column;
                    if (string.IsNullOrEmpty(outcome.Suggestion))
                    {
                        outcome.Suggestion = diagnostic.Suggestion;
                    }
                    outcome.Notes.Add("已用本地语法检查定位：第 " + diagnostic.Line + " 行第 "
                        + diagnostic.Column + " 列，" + diagnostic.Message);
                    return;
                }
            }
            catch (Exception)
            {
                // 定位失败时保持原样，界面会提示使用逐表单调试。
            }
        }

        private static void RunFormByForm(string id, LispBridge.LoadRequestPayload request, LoadOutcome outcome)
        {
            string text = request.Body;
            if (string.IsNullOrEmpty(text))
            {
                try
                {
                    TextFileContent content = TextFileReader.Read(request.FilePath);
                    text = content.Text;
                }
                catch (Exception ex)
                {
                    outcome.FriendlyMessage = "读取源文件失败：" + ex.Message;
                    return;
                }
            }

            LispParseResult parse = LispParser.Parse(text ?? string.Empty);
            List<LispNode> forms = parse.TopLevel;
            outcome.TotalForms = forms.Count;

            if (forms.Count == 0)
            {
                outcome.Success = true;
                outcome.FriendlyMessage = "文件中没有可执行的顶层表单。";
                return;
            }

            StringWriter script = new StringWriter(CultureInfo.InvariantCulture);
            script.Write("(progn (setq __fp_f (open ");
            script.Write(LispScriptRunner.ToLispString(LispBridge.ResultPath(id)));
            script.Write(" \"w\") __fp_stop nil __fp_n 0)");
            for (int i = 0; i < forms.Count; i++)
            {
                script.Write(" (if (not __fp_stop) (progn");
                script.Write(" (setq __fp_r (vl-catch-all-apply (function (lambda () ");
                script.Write(forms[i].RawText);
                script.Write(")) '()))");
                script.Write(" (if (vl-catch-all-error-p __fp_r)");
                script.Write(" (progn (write-line (strcat \"ERR|\" (itoa ");
                script.Write((i + 1).ToString(CultureInfo.InvariantCulture));
                script.Write(") \"|\" (vl-catch-all-error-message __fp_r)) __fp_f) (setq __fp_stop T))");
                script.Write(" (setq __fp_n (1+ __fp_n)))))");
            }
            script.Write(" (if (not __fp_stop) (write-line (strcat \"OK|\" (itoa __fp_n)) __fp_f))");
            script.Write(" (close __fp_f))");

            LispScriptRunner.ScriptResult result = LispScriptRunner.Execute(
                id, script.ToString(), LispScriptRunner.CadScriptEncoding(),
                Path.GetFileName(request.FilePath ?? string.Empty));

            if (result.Ok)
            {
                outcome.Success = true;
                outcome.FormsLoaded = forms.Count;
                outcome.FriendlyMessage = "加载完成：已按顺序执行 " + forms.Count.ToString(CultureInfo.InvariantCulture) + " 个顶层表单。";
                return;
            }

            outcome.Success = false;
            outcome.RawMessage = result.Message;
            if (result.FailedFormIndex > 0 && result.FailedFormIndex <= forms.Count)
            {
                LispNode failed = forms[result.FailedFormIndex - 1];
                outcome.FormIndex = result.FailedFormIndex - 1;
                outcome.Line = failed.Line;
                outcome.Column = failed.Column;
                outcome.FormsLoaded = result.FailedFormIndex - 1;
            }

            ErrorExplanation explanation = LispErrorExplainer.Explain(result.Message);
            outcome.FriendlyMessage = explanation.FriendlyMessage;
            outcome.Suggestion = explanation.Suggestion;
        }

        // ------------------------------------------------------------------
        // 求值
        // ------------------------------------------------------------------

        private static void HandleEval(string id, string payload)
        {
            string expression = ExtractValue(payload, "expression");
            if (string.IsNullOrEmpty(expression))
            {
                LispBridge.WriteResponse(id, false, "求值表达式为空。");
                return;
            }

            string script = "(progn (setq __fp_f (open " + LispScriptRunner.ToLispString(LispBridge.ResultPath(id))
                + " \"w\")) (setq __fp_r (vl-catch-all-apply (function (lambda () " + expression + ")) '()))"
                + " (if (vl-catch-all-error-p __fp_r)"
                + " (write-line (strcat \"ERR|\" (vl-catch-all-error-message __fp_r)) __fp_f)"
                + " (progn (setq __fp_t (vl-catch-all-apply (function (lambda (v) (vl-prin1-to-string v))) (list __fp_r)))"
                + " (if (vl-catch-all-error-p __fp_t) (setq __fp_t \"done\"))"
                + " (write-line (strcat \"OK|\" __fp_t) __fp_f)))"
                + " (close __fp_f))";

            LispScriptRunner.ScriptResult result = LispScriptRunner.Execute(
                id, script, LispScriptRunner.CadScriptEncoding(), "eval");
            if (result.Ok)
            {
                LispBridge.WriteResponse(id, true, "value=" + LispBridge.Escape(result.Message));
            }
            else
            {
                LispBridge.WriteResponse(id, true, "error=" + LispBridge.Escape(result.Message));
            }
        }

        // ------------------------------------------------------------------
        // 编译
        // ------------------------------------------------------------------

        private static void HandleCompile(string id, string payload)
        {
            string source = ExtractValue(payload, "source");
            string output = ExtractValue(payload, "output");
            LispCompileResult result = new LispCompileResult
            {
                SourcePath = source ?? string.Empty,
                OutputPath = output ?? string.Empty
            };

            if (string.IsNullOrEmpty(source) || !File.Exists(source))
            {
                result.FriendlyMessage = "源文件不存在：" + source;
                LispBridge.WriteResponse(id, true, LispBridge.EncodeCompileResult(result));
                return;
            }

            if (string.IsNullOrEmpty(output))
            {
                result.FriendlyMessage = "没有指定输出文件。";
                LispBridge.WriteResponse(id, true, LispBridge.EncodeCompileResult(result));
                return;
            }

            EnsureDirectory(output);

            bool existedBefore;
            long previousSize;
            DateTime previousWrite;
            CaptureOutputState(output, out existedBefore, out previousSize, out previousWrite);

            string script = "(progn (vl-load-com) (vlisp-compile 'st "
                + LispScriptRunner.ToLispString(source) + " "
                + LispScriptRunner.ToLispString(output) + "))";

            LispScriptRunner.ScriptResult executed = LispScriptRunner.Execute(
                id, script, LispScriptRunner.CadScriptEncoding(),
                "compile_" + Path.GetFileName(source));
            result.RawMessage = executed.Message ?? string.Empty;

            if (!executed.Ok)
            {
                result.FriendlyMessage = "vlisp-compile 返回错误：" + executed.Message;
                LispBridge.WriteResponse(id, true, LispBridge.EncodeCompileResult(result));
                return;
            }

            ApplyCompileOutputState(result, output, existedBefore, previousSize, previousWrite);
            if (result.Success)
            {
                result.FriendlyMessage = "编译完成。";
            }
            else if (string.IsNullOrEmpty(result.FriendlyMessage))
            {
                result.FriendlyMessage = "vlisp-compile 返回 " + executed.Message
                    + "，但没有生成新的输出文件，编译可能失败。";
            }

            LispBridge.WriteResponse(id, true, LispBridge.EncodeCompileResult(result));
        }

        private static void HandleVlx(string id, string payload)
        {
            string output = ExtractValue(payload, "output");
            string name = ExtractValue(payload, "name");
            string sourcesText = ExtractValue(payload, "sources");
            LispCompileResult result = new LispCompileResult { OutputPath = output ?? string.Empty };

            List<string> sources = new List<string>();
            if (!string.IsNullOrEmpty(sourcesText))
            {
                string[] parts = sourcesText.Split('|');
                for (int i = 0; i < parts.Length; i++)
                {
                    string path = LispBridge.Unescape(parts[i]).Trim();
                    if (path.Length > 0 && File.Exists(path))
                    {
                        sources.Add(path);
                    }
                }
            }

            if (sources.Count == 0)
            {
                result.FriendlyMessage = "没有可打包的源文件。";
                LispBridge.WriteResponse(id, true, LispBridge.EncodeCompileResult(result));
                return;
            }

            result.SourcePath = sources[0];
            if (string.IsNullOrEmpty(output))
            {
                result.FriendlyMessage = "没有指定 VLX 输出文件。";
                LispBridge.WriteResponse(id, true, LispBridge.EncodeCompileResult(result));
                return;
            }

            EnsureDirectory(output);
            if (string.IsNullOrEmpty(name))
            {
                name = Path.GetFileNameWithoutExtension(output);
            }

            string tempDirectory = Path.Combine(LispBridge.RootDirectory, "prj_" + id);
            string projectPath = Path.Combine(tempDirectory, "project.prj");

            bool existedBefore;
            long previousSize;
            DateTime previousWrite;
            CaptureOutputState(output, out existedBefore, out previousSize, out previousWrite);

            try
            {
                Directory.CreateDirectory(tempDirectory);
                WriteProjectFile(projectPath, name, sources, tempDirectory);
            }
            catch (Exception ex)
            {
                result.FriendlyMessage = "准备 VLX 工程文件失败：" + ex.Message;
                LispBridge.WriteResponse(id, true, LispBridge.EncodeCompileResult(result));
                return;
            }

            string script = "(progn (vl-load-com) (vlisp-compile 'vl "
                + LispScriptRunner.ToLispString(projectPath) + " "
                + LispScriptRunner.ToLispString(output) + "))";

            LispScriptRunner.ScriptResult executed = null;
            try
            {
                executed = LispScriptRunner.Execute(id, script, LispScriptRunner.CadScriptEncoding(),
                    "compile_" + Path.GetFileName(projectPath));
            }
            finally
            {
                // 异步排队时 .prj 还没被 vlisp-compile 读取，先不要删。
                if (executed != null && !executed.Deferred)
                {
                    CleanupDirectory(tempDirectory);
                }
            }

            result.RawMessage = executed.Message ?? string.Empty;
            if (!executed.Ok)
            {
                result.FriendlyMessage = "VLX 编译返回错误：" + executed.Message;
                LispBridge.WriteResponse(id, true, LispBridge.EncodeCompileResult(result));
                return;
            }

            ApplyCompileOutputState(result, output, existedBefore, previousSize, previousWrite);
            if (result.Success)
            {
                result.FriendlyMessage = "VLX 编译完成。";
            }
            else if (string.IsNullOrEmpty(result.FriendlyMessage))
            {
                result.FriendlyMessage = "VLX 编译已执行，但没有生成新的输出文件。返回值：" + executed.Message;
            }

            LispBridge.WriteResponse(id, true, LispBridge.EncodeCompileResult(result));
        }

        /// <summary>
        /// 编译成功判据：vlisp-compile 返回 T（不是 nil），并且输出文件确实新建或被更新。
        /// 只比大小会误判“内容没变的重编译”，所以同时看写入时间。
        /// </summary>
        private static void ApplyCompileOutputState(LispCompileResult result, string output,
            bool existedBefore, long previousSize, DateTime previousWrite)
        {
            string value = (result.RawMessage ?? string.Empty).Trim();
            bool returnedTrue = string.Equals(value, "T", StringComparison.OrdinalIgnoreCase);

            bool created = File.Exists(output);
            result.OutputCreated = created;
            result.OutputSize = created ? new FileInfo(output).Length : 0;

            if (!created)
            {
                result.Success = false;
                if (string.IsNullOrEmpty(result.FriendlyMessage))
                {
                    result.FriendlyMessage = "vlisp-compile 已执行，但没有生成输出文件。返回值：" + value;
                }
                return;
            }

            DateTime currentWrite = File.GetLastWriteTimeUtc(output);
            bool updated = !existedBefore
                || currentWrite != previousWrite
                || result.OutputSize != previousSize;

            if (!returnedTrue)
            {
                result.Success = false;
                if (string.IsNullOrEmpty(result.FriendlyMessage))
                {
                    result.FriendlyMessage = "vlisp-compile 返回 " + (value.Length == 0 ? "空值" : value)
                        + "（不是 T），编译未成功。";
                }
                return;
            }

            if (!updated)
            {
                result.Success = false;
                if (string.IsNullOrEmpty(result.FriendlyMessage))
                {
                    result.FriendlyMessage = "输出文件没有被更新，编译可能失败。返回值：" + value;
                }
                return;
            }

            result.Success = true;
        }

        private static void CaptureOutputState(string output, out bool existed, out long size, out DateTime writeTime)
        {
            existed = File.Exists(output);
            size = existed ? new FileInfo(output).Length : -1;
            writeTime = existed ? File.GetLastWriteTimeUtc(output) : DateTime.MinValue;
        }

        private static void EnsureDirectory(string filePath)
        {
            try
            {
                string directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }
            }
            catch (Exception)
            {
                // 目录创建失败会在随后的编译判据里体现出来。
            }
        }

        /// <summary>生成 VLisp 工程文件；sources 已由编辑器按依赖顺序排好。</summary>
        private static void WriteProjectFile(string projectPath, string name, List<string> sources, string tempDirectory)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(";;; VLisp project file [V2.0] " + (name ?? string.Empty).ToUpperInvariant());
            sb.AppendLine(";;; AUTO-GENERATED by FreeDebugger - DO NOT EDIT MANUALLY");
            sb.AppendLine("(VLISP-PROJECT-LIST");
            sb.AppendLine("  :NAME");
            sb.AppendLine("  " + (name ?? "PROJECT").ToUpperInvariant());
            sb.AppendLine("  :OWN-LIST");
            sb.AppendLine("  (");
            for (int i = 0; i < sources.Count; i++)
            {
                string entry = Path.ChangeExtension(Path.GetFullPath(sources[i]), null);
                sb.AppendLine("   \"" + entry.Replace('\\', '/') + "\"");
            }
            sb.AppendLine("  )");
            sb.AppendLine("  :FAS-DIRECTORY");
            sb.AppendLine("  \"" + EscapeLispPath(tempDirectory) + "\"");
            sb.AppendLine("  :TMP-DIRECTORY");
            sb.AppendLine("  \"" + EscapeLispPath(tempDirectory) + "\"");
            sb.AppendLine("  :PROJECT-KEYS");
            sb.AppendLine("  (:BUILD (:standard) :MERGED T :SAFE-MODE T :MSGLEVEL 1)");
            sb.AppendLine("  :CONTEXT-ID");
            sb.AppendLine("  :AUTOLISP");
            sb.AppendLine(")");
            sb.AppendLine(";;; EOF");

            File.WriteAllText(projectPath, sb.ToString(), Encoding.Default);
        }

        private static string EscapeLispPath(string path)
        {
            return (path ?? string.Empty).Replace("\\", "/");
        }

        private static void CleanupDirectory(string directory)
        {
            try
            {
                if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
            catch (Exception)
            {
                // 临时目录清理失败不影响结果。
            }
        }

        /// <summary>从 key=value 负载里取一个值。</summary>
        private static string ExtractValue(string payload, string key)
        {
            if (string.IsNullOrEmpty(payload))
            {
                return string.Empty;
            }

            string[] lines = payload.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }
                if (string.Equals(lines[i].Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase))
                {
                    return LispBridge.Unescape(lines[i].Substring(eq + 1));
                }
            }
            return string.Empty;
        }
    }
}
