using System;
using System.IO;
using System.Text;
using FreePress.Debugger.Core;
using FreePress.Debugger.UI;

[assembly: ExtensionApplication(typeof(FreePress.Debugger.AutoCAD.LispDebuggerExtension))]

namespace FreePress.Debugger.AutoCAD
{
    public sealed class LispDebuggerExtension : IExtensionApplication
    {
        public void Initialize()
        {
            // 先装兜底再干别的：Initialize 里抛异常等于 NETLOAD 失败，用户只看到"没反应"。
            CrashGuard.Install();

            try
            {
                LispIdeCommands.InstallHost();

                Document document = AcApp.DocumentManager.MdiActiveDocument;
                if (document != null)
                {
                    document.Editor.WriteMessage(
                        "\nFreeDebugger 已加载（" + CadPlatform.DisplayName
                        + "）。独立 IDE 可经文件桥连接本 CAD；LSPCHECK 检查文件，LSPDBG 打开旧版加载窗口。");
                }
            }
            catch (Exception ex)
            {
                // Initialize 可能在没有文档时被调用，忽略输出失败。
                LispCrashLog.Write(ex, "ExtensionApplication.Initialize");
            }
        }

        public void Terminate()
        {
            LispIdeCommands.CloseForm();
            LispDebuggerCommands.CloseForm();
        }
    }

    public static class LispDebuggerCommands
    {
        private static LispDebuggerForm _form;
        private static LoadRequest _pendingRequest;

        public static void CloseForm()
        {
            try
            {
                if (_form != null)
                {
                    LispDebuggerForm form = _form;
                    _form = null;
                    if (!form.IsDisposed)
                    {
                        form.Close();
                    }
                }
            }
            catch (Exception)
            {
                // AutoCAD 退出过程中关闭窗口失败可以忽略。
            }
        }

        /// <summary>
        /// 由窗口调用：保存请求，然后让 AutoCAD 在当前命令结束后执行内部命令 LSPDBG_LOAD。
        /// 这样 acedInvoke 就处于命令上下文中，(command ...) 才能正常工作。
        /// </summary>
        internal static string RequestLoad(LoadRequest request)
        {
            if (request == null)
            {
                return "加载请求为空。";
            }

            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return "当前没有打开的图纸。";
            }

            if (_pendingRequest != null)
            {
                return "已有加载请求正在等待 AutoCAD 执行，请稍候。";
            }

            _pendingRequest = request;
            try
            {
                document.SendStringToExecute("LSPDBG_LOAD ", true, false, false);
            }
            catch (Exception)
            {
                _pendingRequest = null;
                throw;
            }
            return null;
        }

        [CommandMethod("LSPDBG_ERRINFO", CommandFlags.NoHistory | CommandFlags.NoUndoMarker)]
        public static void ShowLastError()
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            CadErrorSnapshot snapshot = CadErrorSnapshot.Last;
            if (snapshot == null)
            {
                document.Editor.WriteMessage(
                    "\n[FreeDebugger] 本次会话还没有记录到运行期错误。"
                    + "\n  崩溃日志目录：" + LispCrashLog.DirectoryPath + "\n");
                return;
            }

            StringBuilder report = new StringBuilder();
            report.AppendLine();
            report.AppendLine("[FreeDebugger] 最近一次错误快照（本次会话第 "
                + CadErrorSnapshot.TotalCount.ToString() + " 条）");
            report.Append(snapshot.ToText());
            report.AppendLine("崩溃日志目录：" + LispCrashLog.DirectoryPath);
            document.Editor.WriteMessage(report.ToString());
        }

        [CommandMethod("LSPDBG_ERRBREAK", CommandFlags.NoHistory | CommandFlags.NoUndoMarker)]
        public static void ToggleErrorBreak()
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            LispBreakpointRuntime.BreakOnError = !LispBreakpointRuntime.BreakOnError;
            document.Editor.WriteMessage(
                "\n[FreeDebugger] 出错暂停：" + (LispBreakpointRuntime.BreakOnError ? "开" : "关")
                + "（仅在调试会话里生效；暂停时可用 LSPDBG_ERRINFO 查看现场）\n");
        }

        [CommandMethod("LSPDBG")]
        public static void ShowWindow()
        {
            if (_form == null || _form.IsDisposed)
            {
                _form = new LispDebuggerForm();
                _form.FormClosed += delegate
                {
                    _form = null;
                    _pendingRequest = null;
                };
            }

            if (!_form.Visible)
            {
                AcApp.ShowModelessDialog(null, _form, false);
            }
            else
            {
                _form.Activate();
                _form.BringToFront();
            }
        }

        [CommandMethod("LSPDBGLOAD")]
        public static void LoadFromCommandLine()
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            PromptResult prompt = document.Editor.GetString("\n输入要加载的 .lsp / .fas / .vlx 文件路径: ");
            if (prompt.Status != PromptStatus.OK)
            {
                return;
            }

            string path = (prompt.StringResult ?? string.Empty).Trim().Trim('"');
            if (path.Length == 0)
            {
                document.Editor.WriteMessage("\n[FreeDebugger] 未输入文件路径。");
                return;
            }

            if (!Path.IsPathRooted(path))
            {
                try
                {
                    string drawingDirectory = Path.GetDirectoryName(document.Name);
                    if (!string.IsNullOrEmpty(drawingDirectory))
                    {
                        path = Path.Combine(drawingDirectory, path);
                    }
                }
                catch (Exception)
                {
                    // 保持原路径，让下面的 GetFullPath 给出更明确的错误。
                }
            }

            try
            {
                path = Path.GetFullPath(path);
            }
            catch (Exception ex)
            {
                document.Editor.WriteMessage("\n[FreeDebugger] 路径无效：" + ex.Message);
                return;
            }

            if (!File.Exists(path))
            {
                document.Editor.WriteMessage("\n[FreeDebugger] 文件不存在：" + path);
                return;
            }

            LispFileInfo info;
            try
            {
                info = LispFileInspector.Inspect(path);
            }
            catch (Exception ex)
            {
                document.Editor.WriteMessage("\n[FreeDebugger] 读取文件失败：" + ex.Message);
                return;
            }

            ShowWindow();
            if (_form != null && !_form.IsDisposed)
            {
                _form.OpenFile(path);
            }

            StringBuilder report = new StringBuilder();
            report.AppendLine();
            report.AppendLine("[FreeDebugger] 文件：" + info.Path);
            report.AppendLine("  格式：" + info.KindLabel + "，大小：" + info.SizeText);

            if (info.IsText && info.Check != null)
            {
                report.AppendLine("  编码：" + info.EncodingName + "，行数：" + info.LineCount.ToString());
                report.AppendLine("  " + info.Check.Summary);
                if (info.Check.HasErrors)
                {
                    int shown = 0;
                    for (int i = 0; i < info.Check.Diagnostics.Count && shown < 30; i++)
                    {
                        LispDiagnostic diagnostic = info.Check.Diagnostics[i];
                        if (diagnostic.Severity != DiagnosticSeverity.Error)
                        {
                            continue;
                        }
                        report.AppendLine("  " + diagnostic);
                        shown++;
                    }
                    report.AppendLine("  已取消加载。输入 LSPDBG 打开窗口查看完整错误和源码位置。");
                    document.Editor.WriteMessage(report.ToString());
                    return;
                }
            }
            else
            {
                for (int i = 0; i < info.Notes.Count; i++)
                {
                    report.AppendLine("  " + info.Notes[i]);
                }
            }

            document.Editor.WriteMessage(report.ToString());

            LoadRequest request = new LoadRequest
            {
                FilePath = info.Path,
                Mode = LoadMode.Standard,
                AllowSyntaxErrors = false,
                FileInfo = info,
                Check = info.Check
            };

            string error = RequestLoad(request);
            if (!string.IsNullOrEmpty(error))
            {
                document.Editor.WriteMessage("\n[FreeDebugger] " + error);
            }
        }

        [CommandMethod("LSPDBG_LOAD", CommandFlags.NoHistory | CommandFlags.NoUndoMarker)]
        public static void ExecutePendingLoad()
        {
            LoadRequest request = _pendingRequest;
            _pendingRequest = null;
            if (request == null)
            {
                return;
            }

            LoadOutcome outcome;
            bool debug = !string.IsNullOrEmpty(request.InstrumentedText);
            if (debug)
            {
                LispIdeCommands.BeginDebugSession();
            }
            else
            {
                LispIdeCommands.EndDebugSession(false);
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
                    Suggestion = "请查看加载日志和 AutoCAD 命令行输出。"
                };
            }
            finally
            {
                if (debug)
                {
                    LispIdeCommands.FlushTrace(false);
                }
            }

            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document != null && outcome != null)
            {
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

            if (_form != null && !_form.IsDisposed)
            {
                _form.OnLoadCompleted(outcome);
            }
        }
    }
}
