using System;
using System.IO;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using FreePress.LispDebugger.Core;
using FreePress.LispDebugger.UI;
using Exception = System.Exception;

[assembly: ExtensionApplication(typeof(FreePress.LispDebugger.AutoCAD.LispDebuggerExtension))]

namespace FreePress.LispDebugger.AutoCAD
{
    public sealed class LispDebuggerExtension : IExtensionApplication
    {
        public void Initialize()
        {
            try
            {
                LispIdeCommands.InstallHost();

                Document document = Application.DocumentManager.MdiActiveDocument;
                if (document != null)
                {
                    document.Editor.WriteMessage(
                        "\nFreeLispDebugger 已加载。独立 IDE 可经文件桥连接本 CAD；LSPCHECK 检查文件，LSPDBG 打开旧版加载窗口。");
                }
            }
            catch (Exception)
            {
                // Initialize 可能在没有文档时被调用，忽略输出失败。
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

            Document document = Application.DocumentManager.MdiActiveDocument;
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
                Application.ShowModelessDialog(null, _form, false);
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
            Document document = Application.DocumentManager.MdiActiveDocument;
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
                document.Editor.WriteMessage("\n[FreeLispDebugger] 未输入文件路径。");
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
                document.Editor.WriteMessage("\n[FreeLispDebugger] 路径无效：" + ex.Message);
                return;
            }

            if (!File.Exists(path))
            {
                document.Editor.WriteMessage("\n[FreeLispDebugger] 文件不存在：" + path);
                return;
            }

            LispFileInfo info;
            try
            {
                info = LispFileInspector.Inspect(path);
            }
            catch (Exception ex)
            {
                document.Editor.WriteMessage("\n[FreeLispDebugger] 读取文件失败：" + ex.Message);
                return;
            }

            ShowWindow();
            if (_form != null && !_form.IsDisposed)
            {
                _form.OpenFile(path);
            }

            StringBuilder report = new StringBuilder();
            report.AppendLine();
            report.AppendLine("[FreeLispDebugger] 文件：" + info.Path);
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
                document.Editor.WriteMessage("\n[FreeLispDebugger] " + error);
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

            Document document = Application.DocumentManager.MdiActiveDocument;
            if (document != null && outcome != null)
            {
                StringBuilder report = new StringBuilder();
                report.AppendLine();
                report.AppendLine("[FreeLispDebugger] " + outcome.Summary);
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
