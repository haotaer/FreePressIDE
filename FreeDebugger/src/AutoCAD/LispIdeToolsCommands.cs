using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using FreePress.Debugger.Core;

namespace FreePress.Debugger.AutoCAD
{
    /// <summary>
    /// CAD 侧的工具命令，把库里的分析类能力（格式化、引用搜索、加载顺序、工程文件、CAD 进程探测）
    /// 做成可以在命令行直接敲的命令，不依赖独立 IDE 是否打开。
    /// </summary>
    public static class LispIdeToolsCommands
    {
        // ------------------------------------------------------------------
        // LSPFMT：格式化一份 .lsp 文件（先备份成 .bak）
        // ------------------------------------------------------------------
        [CommandMethod("LSPFMT", CommandFlags.NoHistory | CommandFlags.NoUndoMarker)]
        public static void FormatFile()
        {
            string path = AskString("要格式化的 .lsp 文件: ", null);
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            path = path.Trim('"');
            if (!File.Exists(path))
            {
                Write("文件不存在：" + path);
                return;
            }

            try
            {
                TextFileContent content = TextFileReader.Read(path);
                string formatted = LispFormatter.Format(content.Text, "\r\n");
                if (string.Equals(formatted, content.Text, StringComparison.Ordinal))
                {
                    Write("已经是规范格式，未改动：" + Path.GetFileName(path));
                    return;
                }

                string backup = path + ".bak";
                File.Copy(path, backup, true);
                File.WriteAllText(path, formatted, content.Encoding ?? new UTF8Encoding(false));
                Write("已格式化 " + Path.GetFileName(path)
                    + "（" + content.Text.Length.ToString(CultureInfo.InvariantCulture) + " → "
                    + formatted.Length.ToString(CultureInfo.InvariantCulture) + " 字符，备份 " + Path.GetFileName(backup) + "）");
            }
            catch (Exception ex)
            {
                Write("格式化失败：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // LSPREFS：在整个目录里搜索某个函数/变量的所有引用
        // ------------------------------------------------------------------
        [CommandMethod("LSPREFS", CommandFlags.NoHistory | CommandFlags.NoUndoMarker)]
        public static void FindReferences()
        {
            string symbol = AskString("要搜索的符号（函数名或变量名）: ", null);
            if (string.IsNullOrEmpty(symbol))
            {
                return;
            }
            symbol = symbol.Trim();
            if (!LispReferenceSearcher.IsValidSymbolName(symbol))
            {
                Write("这不是合法的 AutoLISP 符号名：" + symbol);
                return;
            }

            string folder = AskString("搜索目录: ", CurrentFolder());
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                Write("目录不存在：" + folder);
                return;
            }

            try
            {
                var index = new LispWorkspaceIndex();
                int scanned = index.ScanFolder(folder, true);
                List<LispReference> refs = LispReferenceSearcher.FindReferences(symbol, null, null, index);

                var sb = new StringBuilder();
                sb.AppendLine();
                sb.AppendLine("[FreeDebugger] 符号 " + symbol + " 在 " + scanned.ToString(CultureInfo.InvariantCulture)
                    + " 个文件里出现 " + refs.Count.ToString(CultureInfo.InvariantCulture) + " 次");
                int shown = 0;
                for (int i = 0; i < refs.Count && shown < 30; i++)
                {
                    LispReference r = refs[i];
                    sb.AppendLine("  " + Path.GetFileName(r.FilePath ?? string.Empty) + ":" + r.Line.ToString(CultureInfo.InvariantCulture)
                        + ":" + r.Column.ToString(CultureInfo.InvariantCulture)
                        + (string.IsNullOrEmpty(r.LineText) ? string.Empty : "  " + r.LineText.Trim()));
                    shown++;
                }
                if (refs.Count > shown)
                {
                    sb.AppendLine("  …另有 " + (refs.Count - shown).ToString(CultureInfo.InvariantCulture) + " 处未显示");
                }
                Write(sb.ToString());
            }
            catch (Exception ex)
            {
                Write("搜索失败：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // LSPDEPSORT：按 define/use 关系排出加载顺序
        // ------------------------------------------------------------------
        [CommandMethod("LSPDEPSORT", CommandFlags.NoHistory | CommandFlags.NoUndoMarker)]
        public static void SortLoadOrder()
        {
            string folder = AskString("要排序的目录: ", CurrentFolder());
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                Write("目录不存在：" + folder);
                return;
            }

            try
            {
                var files = new List<string>();
                foreach (string f in Directory.GetFiles(folder, "*.lsp", SearchOption.AllDirectories))
                {
                    files.Add(f);
                }
                foreach (string f in Directory.GetFiles(folder, "*.lisp", SearchOption.AllDirectories))
                {
                    files.Add(f);
                }
                if (files.Count == 0)
                {
                    Write("目录里没有 .lsp 文件：" + folder);
                    return;
                }

                LispDependencyPlan plan = LispDependencySorter.Order(files);
                var sb = new StringBuilder();
                sb.AppendLine();
                sb.AppendLine("[FreeDebugger] 共 " + files.Count.ToString(CultureInfo.InvariantCulture)
                    + " 个文件，依赖排序结果（先加载的在上）：");
                for (int i = 0; i < plan.Ordered.Count; i++)
                {
                    sb.AppendLine("  " + (i + 1).ToString(CultureInfo.InvariantCulture) + ". " + Path.GetFileName(plan.Ordered[i]));
                }
                if (plan.Cycles.Count > 0)
                {
                    sb.AppendLine("  循环依赖 " + plan.Cycles.Count.ToString(CultureInfo.InvariantCulture) + " 组：" + string.Join("、", plan.Cycles.ToArray()));
                }
                if (plan.Warnings.Count > 0)
                {
                    sb.AppendLine("  提示 " + plan.Warnings.Count.ToString(CultureInfo.InvariantCulture) + " 条：" + string.Join("；", plan.Warnings.ToArray()));
                }

                // 同时落一份加载脚本，CAD 里 (load "...") 一遍即可按序加载。
                string script = Path.Combine(folder, "load-order.lsp");
                var body = new StringBuilder();
                body.AppendLine(";; 由 FreePressIDE 生成的加载顺序脚本");
                foreach (string one in plan.Ordered)
                {
                    body.AppendLine("(load \"" + one.Replace("\\", "/") + "\")");
                }
                File.WriteAllText(script, body.ToString(), new UTF8Encoding(false));
                sb.AppendLine("  已生成加载脚本：" + script);
                Write(sb.ToString());
            }
            catch (Exception ex)
            {
                Write("排序失败：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // LSPPROJ：把一个目录做成 .lspPrj 工程文件
        // ------------------------------------------------------------------
        [CommandMethod("LSPPROJ", CommandFlags.NoHistory | CommandFlags.NoUndoMarker)]
        public static void CreateProject()
        {
            string folder = AskString("工程目录: ", CurrentFolder());
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                Write("目录不存在：" + folder);
                return;
            }

            try
            {
                string name = AskString("工程名: ", new DirectoryInfo(folder).Name);
                LispProject project = LispProject.CreateFromFolder(folder, string.IsNullOrEmpty(name) ? "未命名" : name.Trim());
                project.Save();
                Write("已创建工程 " + project.Name + "（" + project.Files.Count.ToString(CultureInfo.InvariantCulture)
                    + " 个文件）→ " + project.ProjectPath);

                // 建完立刻回读一次，确保磁盘上的文件能重新解析出来。
                if (LispProject.IsProjectFile(project.ProjectPath))
                {
                    LispProject reload = LispProject.Load(project.ProjectPath);
                    if (reload != null)
                    {
                        Write("  回读校验通过：" + reload.Files.Count.ToString(CultureInfo.InvariantCulture) + " 个文件");
                    }
                }
            }
            catch (Exception ex)
            {
                Write("创建工程失败：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // LSPCADSTATUS：报告当前 CAD 进程与可执行文件位置
        // ------------------------------------------------------------------
        [CommandMethod("LSPCADSTATUS", CommandFlags.NoHistory | CommandFlags.NoUndoMarker)]
        public static void CadStatus()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine();
                sb.AppendLine("[FreeDebugger] CAD 进程状态");
                sb.AppendLine("  运行中：" + CadLauncher.IsCadRunning());
                string title = CadLauncher.RunningCadTitle();
                sb.AppendLine("  窗口标题：" + (string.IsNullOrEmpty(title) ? "(未取到)" : title));
                string exe = CadLauncher.FindCadExecutable(null);
                sb.AppendLine("  可执行文件：" + (string.IsNullOrEmpty(exe) ? "(未找到)" : exe));
                Write(sb.ToString());
            }
            catch (Exception ex)
            {
                Write("查询失败：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // 辅助
        // ------------------------------------------------------------------

        private static string AskString(string prompt, string defaultValue)
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return null;
            }
            var options = new PromptStringOptions("\n[FreeDebugger] " + prompt)
            {
                AllowSpaces = true,
                UseDefaultValue = !string.IsNullOrEmpty(defaultValue),
                DefaultValue = defaultValue ?? string.Empty
            };
            PromptResult result = document.Editor.GetString(options);
            if (result.Status != PromptStatus.OK)
            {
                return null;
            }
            return result.StringResult;
        }

        private static string CurrentFolder()
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document != null && !string.IsNullOrEmpty(document.Name))
            {
                string dir = Path.GetDirectoryName(document.Name);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    return dir;
                }
            }
            return Environment.CurrentDirectory;
        }

        private static void Write(string message)
        {
            Document document = AcApp.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }
            document.Editor.WriteMessage(string.IsNullOrEmpty(message) ? "\n" : message.EndsWith("\n", StringComparison.Ordinal) ? message : message + "\n");
        }
    }
}
