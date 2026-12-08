using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FreePress.Debugger.Core;

namespace FreePressIde.Project
{
    /// <summary>
    /// LISP 工程的"构建"：AutoLISP 没有编译产物，构建 = 全工程语法/结构检查。
    /// 输出格式与 dotnet build 一致（file(line,col): error CODE: message），
    /// 这样底部"构建输出"面板的双击跳转、错误计数等逻辑对两类工程完全通用。
    /// </summary>
    public static class LispBuildService
    {
        /// <summary>单个文件检查上限，超过则跳过（避免超大文件卡住 UI）。</summary>
        private const long MaxFileBytes = 4L * 1024 * 1024;

        /// <summary>
        /// IDE 构建里降级为"警告"的规则：它们描述的是**合法但需留意**的 AutoLISP 写法，
        /// 直接当错误会让真实工程（FreePress 里 20 处）永远构建失败，失去"构建=可用"的意义。
        ///   LSP040 函数体里又定义了同名函数 —— AutoLISP 允许，命令内重定义 *error* 是常见写法。
        /// 规则本身仍会以警告形式输出，不会被静默吞掉。
        /// </summary>
        private static readonly HashSet<string> DowngradeToWarning = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "LSP040"
        };

        public sealed class BuildSummary
        {
            public int FileCount;
            public int ErrorCount;
            public int WarningCount;
            public int FunctionCount;
            public TimeSpan Elapsed;
            public readonly List<BuildIssue> Issues = new List<BuildIssue>();

            public bool Success { get { return ErrorCount == 0; } }

            public string ToText()
            {
                StringBuilder sb = new StringBuilder();
                sb.Append(Success ? "✅ LISP 工程检查通过" : "❌ LISP 工程检查失败");
                sb.Append("：").Append(FileCount).Append(" 个文件，")
                  .Append(FunctionCount).Append(" 个函数，")
                  .Append(ErrorCount).Append(" 错误 / ").Append(WarningCount).Append(" 警告，耗时 ")
                  .Append(Elapsed.TotalMilliseconds.ToString("0")).Append(" ms");
                return sb.ToString();
            }
        }

        /// <summary>检查工程内所有 LISP 文件；readText 为空时直接读磁盘（用于取编辑器里的最新内容）。</summary>
        public static BuildSummary CheckProject(IEnumerable<string> files, Func<string, string> readText, Action<string> onLine, bool includeInfo = false)
        {
            DateTime started = DateTime.Now;
            BuildSummary summary = new BuildSummary();
            List<string> list = files == null ? new List<string>() : files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            summary.FileCount = list.Count;

            foreach (string file in list)
            {
                if (!File.Exists(file))
                {
                    continue;
                }
                string name = Path.GetFileName(file);
                try
                {
                    FileInfo fi = new FileInfo(file);
                    if (fi.Length > MaxFileBytes)
                    {
                        onLine?.Invoke("⏭ 跳过超大文件: " + name);
                        continue;
                    }
                    string text = readText != null ? readText(file) : File.ReadAllText(file);
                    if (text == null)
                    {
                        continue;
                    }
                    LispCheckResult result = LispFileInspector.CheckText(text, false);
                    summary.FunctionCount += result.Functions != null ? result.Functions.Count : 0;

                    int fileErrors = 0;
                    int fileWarnings = 0;
                    foreach (LispDiagnostic d in result.Diagnostics)
                    {
                        if (d.Severity == DiagnosticSeverity.Info)
                        {
                            // 提示（如少传可选参数）不计入错误/警告，但单文件检查时要能看到。
                            if (includeInfo)
                            {
                                string infoCode = string.IsNullOrEmpty(d.Code) ? "LISPINF" : d.Code;
                                onLine?.Invoke(string.Format("{0}({1},{2}): info {3}: {4}",
                                    file, Math.Max(0, d.Line), Math.Max(0, d.Column), infoCode, d.Message));
                            }
                            continue;
                        }
                        string code = string.IsNullOrEmpty(d.Code) ? "LISP100" : d.Code;
                        bool isError = d.Severity == DiagnosticSeverity.Error && !DowngradeToWarning.Contains(code);
                        if (isError)
                        {
                            summary.ErrorCount++;
                            fileErrors++;
                        }
                        else
                        {
                            summary.WarningCount++;
                            fileWarnings++;
                        }
                        BuildIssue issue = new BuildIssue
                        {
                            File = file,
                            Line = d.Line,
                            Column = d.Column,
                            IsError = isError,
                            Code = code,
                            Message = d.Message
                        };
                        summary.Issues.Add(issue);
                        onLine?.Invoke(Format(issue));
                    }
                    if (fileErrors == 0 && fileWarnings == 0)
                    {
                        onLine?.Invoke("✔ " + name + "  (" + result.FunctionStatsText + ")");
                    }
                }
                catch (Exception ex)
                {
                    BuildIssue issue = new BuildIssue
                    {
                        File = file,
                        Line = 0,
                        Column = 0,
                        IsError = true,
                        Code = "LISP000",
                        Message = "读取/解析失败: " + ex.Message
                    };
                    summary.ErrorCount++;
                    summary.Issues.Add(issue);
                    onLine?.Invoke(Format(issue));
                }
            }
            summary.Elapsed = DateTime.Now - started;
            return summary;
        }

        /// <summary>与 dotnet build 一致的诊断行格式，便于复用解析与双击跳转。</summary>
        public static string Format(BuildIssue issue)
        {
            if (issue == null)
            {
                return string.Empty;
            }
            string location = issue.File;
            if (issue.Line > 0)
            {
                location += "(" + issue.Line;
                if (issue.Column > 0)
                {
                    location += "," + issue.Column;
                }
                location += ")";
            }
            return location + ": " + (issue.IsError ? "error" : "warning") + " " + issue.Code + ": " + issue.Message;
        }
    }
}
