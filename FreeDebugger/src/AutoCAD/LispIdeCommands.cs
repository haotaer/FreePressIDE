using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FreePress.Debugger.Core;
using FreePress.Debugger.UI;

namespace FreePress.Debugger.AutoCAD
{
    /// <summary>
    /// IDE 命令入口。
    ///
    /// 重要约定：WPF/WinForms 按钮的点击不在 AutoCAD 命令上下文中，不能直接调用
    /// acedInvoke。IDE 通过 RequestXxx 保存待办请求，再用 SendStringToExecute 排队
    /// 执行 LSPEDIT_RUN / LSPCOMPILE_RUN / LSPEDIT_EVAL 等内部命令。
    /// </summary>
    public static class LispIdeCommands
    {
        private static LoadRequest _pendingLoad;
        private static string _pendingSource;
        private static string _pendingOutput;
        private static string _pendingVlxSource;
        private static string _pendingVlxOutput;
        private static string _pendingEval;

        /// <summary>编辑器已并入独立 IDE（net9 FreePressIde），CAD 侧调试器不再托管编辑器窗体。</summary>
        public static void CloseForm()
        {
        }

        /// <summary>
        /// 启动 CAD 侧桥：运行时错误监视器 + 文件桥。
        /// 独立 IDE（FreePressIde）通过临时目录中的请求/响应文件与 CAD 通信。
        /// </summary>
        public static void InstallHost()
        {
            // 第一件事：装兜底。之后任何回调里漏出来的异常都只会变成一条日志，
            // 不会从托管代码逃到 CAD 的原生事件循环里把进程带走。
            CrashGuard.Install();

            CadErrorMonitor.ErrorReported += OnCadErrorReported;
            CadErrorMonitor.Install();

            // 启动文件桥：IDE（含独立 EXE）通过临时目录中的请求/响应文件与 CAD 通信，
            // 不再依赖只在 AutoLISP 调用上下文可用的 acedInvoke。
            LispBridgeHost.Start();
        }

        private static void OnCadErrorReported(object sender, CadErrorEventArgs e)
        {
            if (e == null)
            {
                return;
            }

            try
            {
                LispBridge.WriteDebugEvent(e.ToText());
            }
            catch (Exception)
            {
                // 桥写入失败不影响调试流程。
            }
        }

        private static void StopBreakpoints()
        {
            // 结束调试会话时，把运行过程中记录的每一行变量值上报到编辑器并落盘。
            EndDebugSession(true);
        }

        // ------------------------------------------------------------------
        // 调试会话
        // ------------------------------------------------------------------

        /// <summary>断点事件是否已经订阅，避免多次调试运行重复挂接。</summary>
        private static bool _breakHandlerAttached;

        /// <summary>
        /// 开始一次调试会话：重置上一次的计数与轨迹，打开断点与执行轨迹回调，并订阅一次断点事件。
        ///
        /// 会话会保持到用户“停止调试”、下一次普通加载或关闭编辑器为止，
        /// 所以在 CAD 命令行执行被调用的命令时，函数体内的断点同样会命中，
        /// 每一行语句的变量值也会继续被记录。
        /// </summary>
        internal static void BeginDebugSession()
        {
            LispBreakpointRuntime.Reset();
            LispBreakpointRuntime.Enabled = true;
            LispBreakpointRuntime.TraceEnabled = true;
            // 调用栈只在调试会话里维护：普通加载不需要为每个函数入口多付一次回调。
            LispFrameRuntime.Reset();
            LispFrameRuntime.Enabled = true;
            if (!_breakHandlerAttached)
            {
                LispBreakpointRuntime.BreakHit += OnBreakHit;
                _breakHandlerAttached = true;
            }
        }

        /// <summary>结束调试会话；complete 为 true 时把剩余执行轨迹上报并导出文件。</summary>
        internal static void EndDebugSession(bool complete)
        {
            LispBreakpointRuntime.Enabled = false;
            LispBreakpointRuntime.TraceEnabled = false;
            LispBreakpointRuntime.StepRequested = false;
            LispFrameRuntime.Enabled = false;
            LispFrameRuntime.Reset();
            if (_breakHandlerAttached)
            {
                LispBreakpointRuntime.BreakHit -= OnBreakHit;
                _breakHandlerAttached = false;
            }

            if (complete)
            {
                FlushTrace(true);
            }
        }

        /// <summary>
        /// 把尚未上报的执行轨迹（每行语句 + 各变量值）写到编辑器“调试”面板；
        /// finish 为 true 时再导出完整轨迹文件，运行过程因此有据可查。
        /// </summary>
        internal static void FlushTrace(bool finish)
        {
            List<LispTraceRecord> pending = LispBreakpointRuntime.TakeUnreportedTrace(200);
            string summary = BuildTraceSummary(pending);
            if (summary.Length > 0)
            {
                AppendDebugRecord(summary);
            }

            if (!finish || LispBreakpointRuntime.TraceCount == 0)
            {
                return;
            }

            // 轨迹文件不能放在桥目录：桥会定期清理 30 分钟前的临时文件，记录会被删掉。
            string folder = Path.Combine(Path.GetTempPath(), "FreeDebugger", "traces");
            string file = Path.Combine(folder,
                "trace_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".log");
            string exported = LispBreakpointRuntime.ExportTrace(
                file, "FreeDebugger 执行轨迹（每执行一行语句记录一次各变量的值）");
            if (exported.Length > 0)
            {
                AppendDebugRecord("执行轨迹已保存：" + exported);
            }
        }

        private static string BuildTraceSummary(List<LispTraceRecord> records)
        {
            if (records == null || records.Count == 0)
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("执行轨迹（" + records.Count.ToString(CultureInfo.InvariantCulture) + " 条）：")
              .Append(Environment.NewLine);
            for (int i = 0; i < records.Count; i++)
            {
                sb.Append("  ").Append(records[i].Text).Append(Environment.NewLine);
            }
            return sb.ToString().TrimEnd();
        }

        /// <summary>调试记录写到文件桥，供独立 IDE（FreePressIde）读取。</summary>
        private static void AppendDebugRecord(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            try
            {
                LispBridge.WriteDebugEvent(text);
            }
            catch (Exception)
            {
                // 编辑器的调试面板不是必需通道。
            }
        }

        // ------------------------------------------------------------------
        // 排队请求
        // ------------------------------------------------------------------

        internal static string RequestLoad(LoadRequest request)
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return "当前没有打开的图纸。";
            }
            if (request == null)
            {
                return "加载请求为空。";
            }
            if (_pendingLoad != null)
            {
                return "已有加载请求正在等待 AutoCAD 执行，请稍候。";
            }

            _pendingLoad = request;
            try
            {
                document.SendStringToExecute("LSPEDIT_RUN ", true, false, false);
            }
            catch (Exception)
            {
                _pendingLoad = null;
                throw;
            }
            return null;
        }

        internal static string RequestCompile(string sourcePath, string outputPath)
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return "当前没有打开的图纸。";
            }
            if (string.IsNullOrEmpty(sourcePath))
            {
                return "没有可编译的源文件。";
            }
            if (_pendingSource != null)
            {
                return "已有编译请求正在等待 AutoCAD 执行，请稍候。";
            }

            _pendingSource = sourcePath;
            _pendingOutput = outputPath ?? string.Empty;
            try
            {
                document.SendStringToExecute("LSPCOMPILE_RUN ", true, false, false);
            }
            catch (Exception)
            {
                _pendingSource = null;
                _pendingOutput = null;
                throw;
            }
            return null;
        }

        internal static string RequestCompileVlx(string sourcePath, string outputPath)
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return "当前没有打开的图纸。";
            }
            if (string.IsNullOrEmpty(sourcePath))
            {
                return "没有可编译的源文件。";
            }
            if (_pendingVlxSource != null)
            {
                return "已有 VLX 编译请求正在等待 AutoCAD 执行，请稍候。";
            }

            _pendingVlxSource = sourcePath;
            _pendingVlxOutput = outputPath ?? string.Empty;
            try
            {
                document.SendStringToExecute("LSPCOMPILE_VLX_RUN ", true, false, false);
            }
            catch (Exception)
            {
                _pendingVlxSource = null;
                _pendingVlxOutput = null;
                throw;
            }
            return null;
        }

        internal static string RequestEval(string expression)
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return "当前没有打开的图纸。";
            }
            if (string.IsNullOrEmpty(expression))
            {
                return "没有可求值的表达式。";
            }
            if (_pendingEval != null)
            {
                return "已有求值请求正在等待 AutoCAD 执行，请稍候。";
            }

            _pendingEval = expression;
            try
            {
                document.SendStringToExecute("LSPEDIT_EVAL ", true, false, false);
            }
            catch (Exception)
            {
                _pendingEval = null;
                throw;
            }
            return null;
        }

        private static void ClearPending()
        {
            _pendingLoad = null;
            _pendingSource = null;
            _pendingOutput = null;
            _pendingVlxSource = null;
            _pendingVlxOutput = null;
            _pendingEval = null;
        }

        // ------------------------------------------------------------------
        // 用户命令
        // ------------------------------------------------------------------

        /// <summary>执行 IDE 排队的加载/调试请求。必须在命令上下文中运行。</summary>
        [CommandMethod("LSPEDIT_RUN", CommandFlags.NoHistory | CommandFlags.NoUndoMarker)]
        public static void ExecutePendingLoad()
        {
            LoadRequest request = _pendingLoad;
            _pendingLoad = null;
            if (request == null)
            {
                return;
            }

            // 只要带了插桩正文就是调试运行（可能没设断点，但仍有执行轨迹与单步）。
            bool debug = !string.IsNullOrEmpty(request.InstrumentedText);

            LoadOutcome outcome;
            if (debug)
            {
                BeginDebugSession();
            }
            else
            {
                // 普通运行：结束上一次调试会话，避免残留的插桩代码继续触发暂停。
                EndDebugSession(true);
            }

            try
            {
                outcome = LispLoadService.Load(request);
            }
            catch (Exception ex)
            {
                outcome = new LoadOutcome
                {
                    Success = false,
                    Mode = request.Mode,
                    FilePath = request.FilePath,
                    RawMessage = ex.Message,
                    FriendlyMessage = "加载过程中发生未处理异常：" + ex.Message,
                    Suggestion = "请查看输出面板和 AutoCAD 命令行。"
                };
            }

            if (debug)
            {
                // 加载期（顶层表单）执行过的语句与变量值先上报到“调试”面板；
                // 调试会话保持开启，用户在 CAD 命令行执行命令时断点与轨迹继续有效。
                FlushTrace(false);
            }

            WriteOutcomeToCommandLine(outcome);
        }

        [CommandMethod("LSPEDIT_EVAL", CommandFlags.NoHistory | CommandFlags.NoUndoMarker)]
        public static void ExecutePendingEval()
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            string expression = _pendingEval;
            _pendingEval = null;
            if (string.IsNullOrEmpty(expression))
            {
                PromptResult prompt = document.Editor.GetString("\n输入要执行的 AutoLISP 表达式: ");
                if (prompt.Status != PromptStatus.OK)
                {
                    return;
                }
                expression = prompt.StringResult ?? string.Empty;
            }

            expression = expression.Trim();
            if (expression.Length == 0)
            {
                return;
            }

            if (!AcedInvoker.IsAvailable)
            {
                document.Editor.WriteMessage("\n[FreeDebugger] " + AcedInvoker.UnavailableReason);
                return;
            }

            string result;
            try
            {
                result = AcedInvoker.EvalCatch(expression);
            }
            catch (Exception ex)
            {
                result = "求值失败：" + ex.Message;
            }

            document.Editor.WriteMessage("\n[FreeDebugger] " + result);
        }

        /// <summary>编译 IDE 排队的源文件。必须在命令上下文中运行。</summary>
        [CommandMethod("LSPCOMPILE_RUN", CommandFlags.NoHistory | CommandFlags.NoUndoMarker)]
        public static void ExecutePendingCompile()
        {
            string source = _pendingSource;
            string output = _pendingOutput;
            _pendingSource = null;
            _pendingOutput = null;
            if (string.IsNullOrEmpty(source))
            {
                return;
            }

            LispCompileResult result = LispCompilerService.Compile(source, output);
            WriteCompileToCommandLine(result);
        }

        /// <summary>把 IDE 排队的源文件编译打包成 VLX。必须在命令上下文中运行。</summary>
        [CommandMethod("LSPCOMPILE_VLX_RUN", CommandFlags.NoHistory | CommandFlags.NoUndoMarker)]
        public static void ExecutePendingCompileVlx()
        {
            string source = _pendingVlxSource;
            string output = _pendingVlxOutput;
            _pendingVlxSource = null;
            _pendingVlxOutput = null;
            if (string.IsNullOrEmpty(source))
            {
                return;
            }

            LispCompileResult result = LispCompilerService.CompileVlx(source, output);
            WriteCompileToCommandLine(result);
        }

        /// <summary>语法检查 + 符号分析，并把诊断写入 .lispide，供 AI 工具读取。</summary>
        [CommandMethod("LSPCHECK")]
        public static void CheckCommand()
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            string path = ResolveCurrentOrPrompt(document);
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            LispCheckReport report = RunFileCheck(path);
            if (report == null)
            {
                return;
            }

            document.Editor.WriteMessage(report.ToCommandLineText());
        }

        /// <summary>重新输出最近一次诊断（AI 工具可直接读取 .lispide 目录）。</summary>
        [CommandMethod("LSPDIAG")]
        public static void DiagnosticsCommand()
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            string path = ResolveCurrentOrPrompt(document);
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            LispCheckReport report = RunFileCheck(path);
            if (report == null)
            {
                return;
            }

            document.Editor.WriteMessage(report.ToDiagnosticText());
        }

        [CommandMethod("LSPCOMPILE")]
        public static void CompileCommand()
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            string source = PromptPath(document, "\n输入要编译的 .lsp 源文件路径: ");

            if (string.IsNullOrEmpty(source))
            {
                return;
            }

            string outputPath = LispCompilerService.GetDefaultOutputPath(source);
            string error = RequestCompile(source, outputPath);
            if (!string.IsNullOrEmpty(error))
            {
                document.Editor.WriteMessage("\n[FreeDebugger] " + error);
                return;
            }

            document.Editor.WriteMessage("\n[FreeDebugger] 已排队编译：" + source);
        }

        // ------------------------------------------------------------------
        // 检查报告
        // ------------------------------------------------------------------

        internal sealed class LispCheckReport
        {
            public string FilePath { get; set; }
            public LispAnalysisResult Analysis { get; set; }
            public LispDiagnosticExporter.ReportInfo Report { get; set; }

            public LispCheckReport()
            {
                FilePath = string.Empty;
            }

            public string ToCommandLineText()
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine();
                sb.AppendLine("[FreeDebugger] 检查：" + FilePath);
                sb.AppendLine("  " + (Analysis != null ? Analysis.Summary : "无结果"));
                if (Report != null)
                {
                    sb.AppendLine("  AI 报告：" + Report.TextPath);
                    sb.AppendLine("  结构化：" + Report.JsonPath);
                }
                AppendFirstDiagnostics(sb, 30);
                return sb.ToString();
            }

            public string ToDiagnosticText()
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine();
                sb.AppendLine("[FreeDebugger] 诊断（gcc 风格，可直接交给 AI 工具）");
                AppendFirstDiagnostics(sb, 200);
                if (Report != null)
                {
                    sb.AppendLine("  完整报告：" + Report.TextPath);
                }
                return sb.ToString();
            }

            private void AppendFirstDiagnostics(StringBuilder sb, int limit)
            {
                if (Analysis == null)
                {
                    return;
                }

                int shown = 0;
                for (int i = 0; i < Analysis.Diagnostics.Count && shown < limit; i++)
                {
                    LispDiagnostic diagnostic = Analysis.Diagnostics[i];
                    sb.Append("  ");
                    sb.Append(FilePath);
                    sb.Append(':');
                    sb.Append(diagnostic.Line.ToString(CultureInfo.InvariantCulture));
                    sb.Append(':');
                    sb.Append(Math.Max(1, diagnostic.Column).ToString(CultureInfo.InvariantCulture));
                    sb.Append(": ");
                    sb.Append(diagnostic.Severity == DiagnosticSeverity.Error ? "error"
                        : diagnostic.Severity == DiagnosticSeverity.Warning ? "warning" : "info");
                    sb.Append(' ');
                    sb.Append(diagnostic.Code);
                    sb.Append(": ");
                    sb.Append(diagnostic.Message);
                    sb.AppendLine();
                    shown++;
                }

                if (shown == 0)
                {
                    sb.AppendLine("  未发现问题。");
                }
            }
        }

        internal static LispCheckReport RunFileCheck(string path)
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;

            if (!File.Exists(path))
            {
                if (document != null)
                {
                    document.Editor.WriteMessage("\n[FreeDebugger] 文件不存在：" + path);
                }
                return null;
            }

            TextFileContent content;
            try
            {
                content = TextFileReader.Read(path);
            }
            catch (Exception ex)
            {
                if (document != null)
                {
                    document.Editor.WriteMessage("\n[FreeDebugger] 读取失败：" + ex.Message);
                }
                return null;
            }

            LispAnalysisResult analysis = LispAnalyzer.Analyze(content.Text, null, true);
            LispDiagnosticExporter.ReportInfo report = LispDiagnosticExporter.Write(
                GetWorkspaceFolder(), path, analysis.Diagnostics,
                "check", analysis.Summary);

            return new LispCheckReport
            {
                FilePath = path,
                Analysis = analysis,
                Report = report
            };
        }

        internal static string GetWorkspaceFolder()
        {
            // 编辑器已并入独立 IDE，CAD 侧没有进程内工作区；回退到当前图纸目录。
            return string.Empty;
        }

        // ------------------------------------------------------------------
        // 断点命中
        // ------------------------------------------------------------------

        internal static void OnBreakHit(object sender, LispBreakEventArgs e)
        {
            if (e == null)
            {
                return;
            }

            string sourceLine = ReadSourceLine(e.FilePath, e.Line);
            Func<string, string> evaluator = delegate(string expression)
            {
                if (!AcedInvoker.IsAvailable)
                {
                    return AcedInvoker.UnavailableReason;
                }
                return AcedInvoker.EvalCatch(expression);
            };

            try
            {
                using (LispBreakDialog dialog = new LispBreakDialog(e, sourceLine, evaluator))
                {
                    AcApp.ShowModalDialog(dialog);
                }
            }
            catch (Exception)
            {
                // 无法显示暂停窗口时按“继续”处理，避免调试会话无法结束。
                e.Action = LispBreakAction.Continue;
            }

            // 用户点了“单步”：下一条语句（执行轨迹回调）处立即再次暂停。
            if (e.Action == LispBreakAction.Continue && e.ContinueWithStep)
            {
                LispBreakpointRuntime.StepRequested = true;
            }
        }

        /// <summary>
        /// 自研求值器（路线 A）暂停回调：弹暂停窗口，让用户决定继续 / 单步 / 停止。
        /// 求值器在回调返回后根据 e.Action / e.ContinueWithStep 控流，无需在此额外请求单步。
        /// </summary>
        internal static void OnInterpreterBreak(LispBreakEventArgs e)
        {
            if (e == null)
            {
                return;
            }

            string sourceLine = ReadSourceLine(e.FilePath, e.Line);

            try
            {
                using (LispBreakDialog dialog = new LispBreakDialog(e, sourceLine, null))
                {
                    AcApp.ShowModalDialog(dialog);
                }
            }
            catch (Exception)
            {
                // 无法显示暂停窗口时按“继续”处理，避免调试会话无法结束。
                e.Action = LispBreakAction.Continue;
            }
        }

        private static string ReadSourceLine(string path, int line)
        {
            try
            {
                if (line <= 0 || string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    return string.Empty;
                }

                string[] lines = TextFileReader.Read(path).Text.Split('\n');
                if (line > lines.Length)
                {
                    return string.Empty;
                }
                return (lines[line - 1] ?? string.Empty).TrimEnd();
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        // ------------------------------------------------------------------
        // 输出
        // ------------------------------------------------------------------

        private static void WriteOutcomeToCommandLine(LoadOutcome outcome)
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null || outcome == null)
            {
                return;
            }

            StringBuilder report = new StringBuilder();
            report.AppendLine();
            report.AppendLine("[FreeDebugger] " + outcome.Summary);
            if (!outcome.Success)
            {
                if (!string.IsNullOrEmpty(outcome.RawMessage))
                {
                    report.AppendLine("  原始错误：" + outcome.RawMessage);
                }
                if (!string.IsNullOrEmpty(outcome.Suggestion))
                {
                    report.AppendLine("  建议：" + outcome.Suggestion);
                }
            }
            else if (!string.IsNullOrEmpty(outcome.LastValue))
            {
                report.AppendLine("  最后一个值：" + TextUtil.Truncate(outcome.LastValue, 500));
            }
            document.Editor.WriteMessage(report.ToString());
        }

        private static void WriteCompileToCommandLine(LispCompileResult result)
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null || result == null)
            {
                return;
            }

            StringBuilder report = new StringBuilder();
            report.AppendLine();
            report.AppendLine("[FreeDebugger] " + result.Summary);
            if (!result.Success)
            {
                if (!string.IsNullOrEmpty(result.RawMessage))
                {
                    report.AppendLine("  原始输出：" + TextUtil.Truncate(result.RawMessage, 800));
                }
                if (!string.IsNullOrEmpty(result.FriendlyMessage))
                {
                    report.AppendLine("  " + result.FriendlyMessage);
                }
            }
            document.Editor.WriteMessage(report.ToString());
        }

        // ------------------------------------------------------------------
        // 输入
        // ------------------------------------------------------------------

        private static string ResolveCurrentOrPrompt(Document document)
        {
            return PromptPath(document, "\n输入要检查的 .lsp 文件路径: ");
        }

        private static string PromptPath(Document document, string prompt)
        {
            PromptResult result = document.Editor.GetString(prompt);
            if (result.Status != PromptStatus.OK)
            {
                return string.Empty;
            }

            string path = (result.StringResult ?? string.Empty).Trim().Trim('"');
            if (path.Length == 0)
            {
                return string.Empty;
            }

            try
            {
                if (!Path.IsPathRooted(path))
                {
                    string drawingDirectory = Path.GetDirectoryName(document.Name);
                    if (!string.IsNullOrEmpty(drawingDirectory))
                    {
                        path = Path.Combine(drawingDirectory, path);
                    }
                }
                return Path.GetFullPath(path);
            }
            catch (Exception ex)
            {
                document.Editor.WriteMessage("\n[FreeDebugger] 路径无效：" + ex.Message);
                return string.Empty;
            }
        }
    }
}
