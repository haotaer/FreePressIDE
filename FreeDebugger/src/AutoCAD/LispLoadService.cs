using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using FreePress.Debugger.Core;

namespace FreePress.Debugger.AutoCAD
{
    /// <summary>
    /// 负责真正把文件交给 AutoCAD：
    /// 1) 标准 load（.lsp/.fas/.vlx）；
    /// 2) LSP 逐表单调试：按顺序对一个顶层表单求值，出错时能给出顶层表单起始行。
    /// </summary>
    public static class LispLoadService
    {
        public static LoadOutcome Load(LoadRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException("request");
            }

            Stopwatch stopwatch = Stopwatch.StartNew();
            LoadOutcome outcome = new LoadOutcome
            {
                FilePath = request.FilePath ?? string.Empty,
                Mode = request.Mode
            };

            try
            {
                bool isText = request.FileInfo != null
                    ? request.FileInfo.IsText
                    : (request.FilePath ?? string.Empty).EndsWith(".lsp", StringComparison.OrdinalIgnoreCase);

                // 编译产物（.vlx/.fas）没有源码行号，打断点、走单步、报错误行都无意义。
                // 先扫一遍把里面认得出的命令名登记进备注，让用户知道"这文件认得，但只能当黑盒加载"。
                if (LispCompiledScanner.IsCompiledFile(request.FilePath))
                {
                    List<string> compiledSymbols = LispCompiledScanner.ScanFile(request.FilePath);
                    outcome.Notes.Add("这是编译产物，无法插入断点或单步；只做整份加载。"
                        + (compiledSymbols.Count > 0
                            ? " 扫描到 " + compiledSymbols.Count.ToString(CultureInfo.InvariantCulture) + " 个可用符号（前 8 个："
                              + string.Join("、", compiledSymbols.GetRange(0, Math.Min(8, compiledSymbols.Count)).ToArray()) + "）。"
                            : string.Empty));
                }

                if (isText && request.Check == null)
                {
                    TextFileContent content = TextFileReader.Read(request.FilePath);
                    request.Check = LispSyntaxChecker.Check(content.Text);
                }

                if (request.Check != null && request.Check.HasErrors && !request.AllowSyntaxErrors)
                {
                    outcome.Success = false;
                    outcome.RawMessage = "语法检查发现 " + request.Check.ErrorCount.ToString(CultureInfo.InvariantCulture) + " 个错误。";
                    outcome.FriendlyMessage = outcome.RawMessage + " 已取消加载。";
                    outcome.Suggestion = "先修复语法错误；如果确认要强行加载，请在窗口中确认“仍然加载”。";
                    return outcome;
                }

                if (request.Check != null && request.Check.HasErrors && request.AllowSyntaxErrors)
                {
                    outcome.Notes.Add("已忽略 " + request.Check.ErrorCount.ToString(CultureInfo.InvariantCulture) + " 个语法错误继续加载。");
                }

                if (!AcedInvoker.IsAvailable)
                {
                    outcome.Success = false;
                    outcome.RawMessage = AcedInvoker.UnavailableReason;
                    outcome.FriendlyMessage = "无法调用 AutoLISP：找不到 acedInvoke。";
                    outcome.Suggestion = "请确认 FreeDebugger.dll 是在 AutoCAD 内通过 NETLOAD 加载的，并在命令上下文中执行加载。";
                    return outcome;
                }

                if (AcApp.DocumentManager.MdiActiveDocument == null)
                {
                    outcome.Success = false;
                    outcome.RawMessage = "当前没有打开的 AutoCAD 文档。";
                    outcome.FriendlyMessage = "当前没有打开的图纸，无法执行 AutoLISP。";
                    outcome.Suggestion = "新建或打开一个图纸后重试。";
                    return outcome;
                }

                if (request.InstrumentedText != null && request.InstrumentedText.Length > 0 && isText)
                {
                    outcome.Mode = LoadMode.FormByForm;
                    LoadInstrumented(request, outcome);
                }
                else if (request.Mode == LoadMode.FormByForm && isText)
                {
                    bool forceStandard = request.Check != null && request.Check.HasErrors;
                    if (forceStandard)
                    {
                        outcome.Mode = LoadMode.Standard;
                        outcome.Notes.Add("文件存在语法错误，逐表单模式可能破坏包装表达式，已改用标准 load。");
                        LoadStandard(request, outcome);
                    }
                    else
                    {
                        LoadFormByForm(request, outcome);
                    }
                }
                else
                {
                    if (request.Mode == LoadMode.FormByForm)
                    {
                        outcome.Mode = LoadMode.Standard;
                        outcome.Notes.Add("FAS/VLX 不支持逐表单调试，已自动改用标准 load。");
                    }

                    LoadStandard(request, outcome);
                }
            }
            catch (Exception ex)
            {
                outcome.Success = false;
                outcome.RawMessage = ex.Message;
                ErrorExplanation explanation = LispErrorExplainer.Explain(ex.Message);
                outcome.FriendlyMessage = "加载失败：" + explanation.FriendlyMessage;
                outcome.Suggestion = explanation.Suggestion;
            }
            finally
            {
                stopwatch.Stop();
                outcome.ElapsedMs = stopwatch.ElapsedMilliseconds;
            }

            return outcome;
        }

        private static void LoadStandard(LoadRequest request, LoadOutcome outcome)
        {
            outcome.Notes.Add("使用标准 (load ...) 加载；这种方式与在命令行执行 (load) 基本一致。");

            string loadPath = request.FilePath;
            bool temporary = false;
            try
            {
                bool isText = request.FileInfo != null
                    ? request.FileInfo.IsText
                    : (request.FilePath ?? string.Empty).EndsWith(".lsp", StringComparison.OrdinalIgnoreCase);

                if (isText)
                {
                    TextFileContent content = TextFileReader.Read(request.FilePath);
                    string note;
                    loadPath = LispEncodingAdapter.PrepareForLoad(request.FilePath, content, out temporary, out note);
                    if (!string.IsNullOrEmpty(note))
                    {
                        outcome.Notes.Add(note);
                    }
                }
            }
            catch (Exception ex)
            {
                outcome.Notes.Add("编码检查失败，按原文件加载：" + ex.Message);
                loadPath = request.FilePath;
                temporary = false;
            }

            string response;
            try
            {
                response = AcedInvoker.LoadFile(loadPath);
            }
            finally
            {
                if (temporary)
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
            }

            bool ok;
            string payload = ParseResponse(response, out ok);

            if (temporary && payload != null)
            {
                // 把临时文件路径换回真实文件路径，方便用户定位。
                payload = payload.Replace(loadPath, request.FilePath ?? string.Empty);
            }

            if (ok)
            {
                outcome.Success = true;
                outcome.FormsLoaded = request.Check != null ? request.Check.Forms.Count : 0;
                outcome.TotalForms = outcome.FormsLoaded;
                outcome.LastValue = TextUtil.Truncate(payload, 800);
                outcome.FriendlyMessage = "AutoLISP load 执行成功。";
                outcome.Suggestion = string.Empty;
            }
            else
            {
                outcome.Success = false;
                outcome.RawMessage = payload;
                ErrorExplanation explanation = LispErrorExplainer.Explain(payload);
                outcome.FriendlyMessage = explanation.FriendlyMessage;
                outcome.Suggestion = explanation.Suggestion;
            }
        }

        private static void LoadFormByForm(LoadRequest request, LoadOutcome outcome)
        {
            List<LispForm> forms = request.Check != null ? request.Check.Forms : new List<LispForm>();
            outcome.TotalForms = forms.Count;
            outcome.Notes.Add("逐表单调试：按顺序求值每个顶层表单；错误行是该顶层表单的起始行。");
            outcome.Notes.Add("逐表单调试不会执行 load 的文件级包装，但会保留表单之间的全局变量和函数定义。");

            if (forms.Count == 0)
            {
                outcome.Success = true;
                outcome.FriendlyMessage = "文件中没有可执行的顶层表单。";
                outcome.Suggestion = string.Empty;
                return;
            }

            for (int i = 0; i < forms.Count; i++)
            {
                LispForm form = forms[i];
                LispFrameRuntime.BeginTopLevel(request.FilePath, form.StartLine);
                string response;
                try
                {
                    response = AcedInvoker.EvalForm(form.Text);
                }
                catch (Exception ex)
                {
                    outcome.Success = false;
                    outcome.RawMessage = ex.Message;
                    outcome.FormIndex = form.Index;
                    outcome.Line = form.StartLine;
                    outcome.Column = form.StartColumn;
                    outcome.FriendlyMessage = "执行第 " + (form.Index + 1).ToString(CultureInfo.InvariantCulture) +
                        " 个顶层表单时，acedInvoke 调用失败：" + ex.Message;
                    outcome.Suggestion = "确认加载是在 LSPDBG_LOAD 命令上下文中执行；如果状态是 RTERROR(-5001)，请先运行语法检查。";
                    return;
                }

                bool ok;
                string payload = ParseResponse(response, out ok);

                if (!ok)
                {
                    outcome.Success = false;
                    outcome.RawMessage = payload;
                    outcome.FormIndex = form.Index;
                    outcome.Line = form.StartLine;
                    outcome.Column = form.StartColumn;
                    ErrorExplanation explanation = LispErrorExplainer.Explain(payload);
                    outcome.FriendlyMessage = explanation.FriendlyMessage;
                    outcome.Suggestion = explanation.Suggestion;
                    return;
                }

                outcome.FormsLoaded++;
                outcome.LastValue = TextUtil.Truncate(payload, 800);
            }

            outcome.Success = true;
            outcome.FriendlyMessage = "逐表单执行成功。";
            outcome.Suggestion = string.Empty;
        }

        /// <summary>
        /// 执行带断点插桩的源码：按顶层表单顺序求值，断点由 __freelsp_break 回调暂停。
        /// 插桩片段是行内插入的，所以表单行号与原始文件一致。
        /// </summary>
        private static void LoadInstrumented(LoadRequest request, LoadOutcome outcome)
        {
            LispParseResult parse = LispParser.Parse(request.InstrumentedText ?? string.Empty);
            List<LispNode> forms = parse.TopLevel;
            outcome.TotalForms = forms.Count;
            outcome.Notes.Add("调试模式：执行带断点插桩的源码，共 " + forms.Count.ToString(CultureInfo.InvariantCulture) + " 个顶层表单。");
            if (request.BreakpointLines != null && request.BreakpointLines.Count > 0)
            {
                outcome.Notes.Add("本次断点行：" + string.Join(", ", request.BreakpointLines.ConvertAll(
                    delegate(int line) { return line.ToString(CultureInfo.InvariantCulture); }).ToArray()));
            }

            if (forms.Count == 0)
            {
                outcome.Success = true;
                outcome.FriendlyMessage = "文件中没有可执行的顶层表单。";
                return;
            }

            for (int i = 0; i < forms.Count; i++)
            {
                LispNode form = forms[i];
                // 顶层表单之间没有调用关系：先把调用栈清空，再执行。
                LispFrameRuntime.BeginTopLevel(request.FilePath, form.Line);
                string response;
                try
                {
                    response = AcedInvoker.EvalForm(form.RawText);
                }
                catch (Exception ex)
                {
                    outcome.Success = false;
                    outcome.RawMessage = ex.Message;
                    ApplyPreciseLocation(outcome, form.Line, form.Column);
                    outcome.FriendlyMessage = "执行第 " + (outcome.Line ?? form.Line).ToString(CultureInfo.InvariantCulture) +
                        " 行时 acedInvoke 调用失败：" + ex.Message;
                    outcome.Suggestion = "确认调试是在 LISPEDIT_RUN 命令上下文中执行。";
                    return;
                }

                bool ok;
                string payload = ParseResponse(response, out ok);
                if (!ok)
                {
                    if (LispBreakpointRuntime.IsStopMessage(payload))
                    {
                        outcome.Success = false;
                        outcome.Stopped = true;
                        outcome.RawMessage = payload;
                        ApplyPreciseLocation(outcome, form.Line, form.Column);
                        outcome.FriendlyMessage = "调试已停止（用户在断点处停止）。";
                        outcome.Suggestion = string.Empty;
                        return;
                    }

                    outcome.Success = false;
                    outcome.RawMessage = payload;
                    ApplyPreciseLocation(outcome, form.Line, form.Column);
                    ErrorExplanation explanation = LispErrorExplainer.Explain(payload);
                    outcome.FriendlyMessage = explanation.FriendlyMessage;
                    outcome.Suggestion = explanation.Suggestion;
                    return;
                }

                outcome.FormsLoaded++;
                outcome.LastValue = TextUtil.Truncate(payload, 800);
            }

            outcome.Success = true;
            outcome.FriendlyMessage = "调试运行完成。";
            outcome.Suggestion = string.Empty;
        }

        /// <summary>
        /// 调试会话报错时优先用插桩轨迹的最内层位置，其次用最后一条 trace；
        /// 两者都没有才退回顶层表单起始行。这样“函数体第 3 行出错”不会被报成文件第 1 行。
        /// </summary>
        private static void ApplyPreciseLocation(LoadOutcome outcome, int fallbackLine, int fallbackColumn)
        {
            string file;
            int line;
            if (LispFrameRuntime.TryGetTopLocation(out file, out line))
            {
                outcome.Line = line;
                outcome.Column = 0;
                if (!string.IsNullOrEmpty(file))
                {
                    outcome.FilePath = file;
                }
                return;
            }

            if (LispBreakpointRuntime.LastTraceLine > 0)
            {
                outcome.Line = LispBreakpointRuntime.LastTraceLine;
                outcome.Column = 0;
                if (!string.IsNullOrEmpty(LispBreakpointRuntime.LastTraceFile))
                {
                    outcome.FilePath = LispBreakpointRuntime.LastTraceFile;
                }
                return;
            }

            outcome.Line = fallbackLine;
            outcome.Column = fallbackColumn;
        }

        private static string ParseResponse(string response, out bool ok)
        {
            if (string.IsNullOrEmpty(response))
            {
                ok = true;
                return "nil";
            }

            if (response.StartsWith("OK|", StringComparison.Ordinal))
            {
                ok = true;
                return response.Substring(3);
            }

            if (response.StartsWith("ERR|", StringComparison.Ordinal))
            {
                ok = false;
                return response.Substring(4);
            }

            // 理论上包装表达式总是返回 OK| 或 ERR|；这里兼容其他返回值。
            ok = true;
            return response;
        }
    }
}
