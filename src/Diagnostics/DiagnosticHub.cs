using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FreePressIde.Editing;
using FreePressIde.Project;

namespace FreePressIde.Diagnostics
{
    /// <summary>语言/技术栈名称常量，避免各处拼字符串。</summary>
    public static class DiagnosticLanguages
    {
        public const string CSharp = "C#";
        public const string Cpp = "C++";
        public const string Lisp = "AutoLISP";
        public const string Fdcl = "FDCL";
        public const string Dcl = "DCL";
        public const string Grx = "GRX";
        public const string NxOpen = "NXOpen";
        public const string Other = "其他";

        public static string Detect(string pathOrProject)
        {
            if (string.IsNullOrEmpty(pathOrProject)) return Other;
            string ext = Path.GetExtension(pathOrProject).ToLowerInvariant();
            switch (ext)
            {
                case ".cs":
                case ".csproj":
                    return CSharp;
                case ".cpp":
                case ".c":
                case ".h":
                case ".hpp":
                case ".vcxproj":
                    return Cpp;
                case ".lsp":
                case ".fas":
                case ".vlx":
                case ".prj":
                    return Lisp;
                case ".fdcl":
                case ".fdb":
                case ".fdc":
                    return Fdcl;
                case ".dcl":
                    return Dcl;
                case ".grx":
                    return Grx;
                case ".dll":
                case ".exe":
                    return Other;
                default:
                    return Other;
            }
        }

        public static string DetectHost(string projectPath)
        {
            if (string.IsNullOrEmpty(projectPath)) return "IDE";
            string lower = projectPath.ToLowerInvariant();
            if (lower.Contains("zwcad") || lower.Contains("中望")) return "ZWCAD";
            if (lower.Contains("gstarcad") || lower.Contains("浩辰")) return "GstarCAD";
            if (lower.Contains("nx") || lower.Contains("ug")) return "NX";
            if (lower.Contains("autocad") || lower.Contains("arx") || lower.Contains("acad")) return "AutoCAD";
            return "IDE";
        }
    }

    /// <summary>
    /// 全语言 / 全宿主诊断总线。
    ///
    /// 目标不是取代各语言的调试器，而是让构建、加载、运行、调试四个阶段产生的
    /// 错误都落到同一张表里：带语言、宿主、阶段、文件行列、代码、栈和内部异常。
    /// 诊断中心只读这里，不再分别去翻“问题 / 输出 / 运行期错误”三个面板。
    /// </summary>
    public static class DiagnosticHub
    {
        private const int MaxItems = 3000;
        private static readonly object Gate = new object();
        private static readonly List<Diagnostic> Items = new List<Diagnostic>();
        private static int _version;

        /// <summary>任何新增/去重/清空都会触发；UI 自行 Dispatcher 切线程。</summary>
        public static event Action Changed;

        public static int Version { get { lock (Gate) return _version; } }

        public static IReadOnlyList<Diagnostic> Snapshot()
        {
            lock (Gate) return Items.ToList();
        }

        public static void Clear()
        {
            lock (Gate)
            {
                Items.Clear();
                _version++;
            }
            RaiseChanged();
        }

        /// <summary>按来源/阶段清空，便于重新构建时只清构建诊断。</summary>
        public static int RemoveWhere(Func<Diagnostic, bool> predicate)
        {
            int removed;
            lock (Gate)
            {
                removed = Items.RemoveAll(d => predicate != null && predicate(d));
                if (removed > 0) _version++;
            }
            if (removed > 0) RaiseChanged();
            return removed;
        }

        public static Diagnostic Report(Diagnostic diagnostic)
        {
            if (diagnostic == null) return null;
            Normalize(diagnostic);
            lock (Gate)
            {
                Diagnostic existing = Items.FirstOrDefault(d => Same(d, diagnostic));
                if (existing != null)
                {
                    existing.RepeatCount++;
                    existing.TimestampUtc = diagnostic.TimestampUtc;
                    if (!string.IsNullOrEmpty(diagnostic.StackTrace)) existing.StackTrace = diagnostic.StackTrace;
                    if (!string.IsNullOrEmpty(diagnostic.InnerException)) existing.InnerException = diagnostic.InnerException;
                    _version++;
                    RaiseChanged();
                    return existing;
                }
                Items.Add(diagnostic);
                if (Items.Count > MaxItems) Items.RemoveRange(0, Items.Count - MaxItems);
                _version++;
            }
            RaiseChanged();
            return diagnostic;
        }

        public static Diagnostic ReportException(Exception exception, string language, string host, string phase,
            string file = null, int line = 0, int column = 0, string projectPath = null, string origin = null)
        {
            if (exception == null) return null;
            while (exception is AggregateException && exception.InnerException != null)
            {
                exception = exception.InnerException;
            }

            if (string.IsNullOrEmpty(file) || line <= 0)
            {
                try
                {
                    var trace = new StackTrace(exception, true);
                    foreach (System.Diagnostics.StackFrame frame in trace.GetFrames() ?? new System.Diagnostics.StackFrame[0])
                    {
                        if (frame == null) continue;
                        string frameFile = frame.GetFileName();
                        int frameLine = frame.GetFileLineNumber();
                        if (!string.IsNullOrEmpty(frameFile) && frameLine > 0)
                        {
                            file = frameFile;
                            line = frameLine;
                            column = frame.GetFileColumnNumber();
                            break;
                        }
                    }
                }
                catch
                {
                    // 没有 PDB 时保留调用方给的位置。
                }
            }

            var sb = new StringBuilder();
            Exception inner = exception.InnerException;
            int guard = 0;
            while (inner != null && guard++ < 8)
            {
                sb.AppendLine(inner.GetType().Name + ": " + inner.Message);
                inner = inner.InnerException;
            }

            return Report(new Diagnostic
            {
                Severity = MarkerSeverity.Error,
                Language = language ?? DiagnosticLanguages.Other,
                Host = host ?? "IDE",
                Phase = phase ?? "运行",
                FilePath = file ?? string.Empty,
                Source = file ?? string.Empty,
                Line = line,
                Column = column,
                Code = exception.GetType().Name,
                Message = exception.GetType().Name + ": " + exception.Message,
                InnerException = sb.ToString().Trim(),
                StackTrace = exception.StackTrace ?? string.Empty,
                Details = exception.ToString(),
                ProjectPath = projectPath ?? string.Empty,
                Origin = origin ?? "异常",
                Advice = BuildDiagnostics.Advice(new BuildIssue
                {
                    Code = exception.GetType().Name,
                    Message = exception.Message
                })
            });
        }

        public static int ImportBuildLog(string log, string language, string host, string phase, string projectPath = null)
        {
            if (string.IsNullOrEmpty(log)) return 0;
            int count = 0;
            foreach (string line in log.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                if (ImportBuildLine(line, language, host, phase, projectPath) != null) count++;
            }
            return count;
        }

        /// <summary>解析一行构建输出；不是 error/warning 返回 null。</summary>
        public static Diagnostic ImportBuildLine(string line, string language, string host, string phase, string projectPath = null)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            string text = line.TrimEnd();
            if (text.IndexOf("0 Error", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("0 Warning", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("已成功生成", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("Build succeeded", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return null;
            }

            Match m = WithLocation.Match(text);
            if (!m.Success)
            {
                m = GccLocation.Match(text);
            }
            if (!m.Success)
            {
                m = LinkerOnly.Match(text);
            }
            if (!m.Success)
            {
                m = GenericOnly.Match(text);
            }
            if (!m.Success) return null;

            string severity = m.Groups["sev"].Value.ToLowerInvariant();
            string code = m.Groups["code"].Success ? m.Groups["code"].Value : string.Empty;
            string message = m.Groups["msg"].Value.Trim();
            if (string.IsNullOrEmpty(message)) return null;

            string file = m.Groups["file"].Success ? m.Groups["file"].Value.Trim().Trim('"') : string.Empty;
            int lineNo = 0, column = 0;
            int.TryParse(m.Groups["line"].Value, out lineNo);
            int.TryParse(m.Groups["col"].Value, out column);
            if (!string.IsNullOrEmpty(file) && !Path.IsPathRooted(file) && !string.IsNullOrEmpty(projectPath))
            {
                try
                {
                    string baseDir = Directory.Exists(projectPath) ? projectPath : Path.GetDirectoryName(projectPath);
                    if (!string.IsNullOrEmpty(baseDir))
                    {
                        string candidate = Path.GetFullPath(Path.Combine(baseDir, file));
                        if (File.Exists(candidate)) file = candidate;
                    }
                }
                catch
                {
                    // 保留原始相对路径。
                }
            }

            var issue = new BuildIssue
            {
                File = file,
                Line = lineNo,
                Column = column,
                IsError = severity.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0,
                Code = code,
                Message = message
            };
            return Report(new Diagnostic
            {
                Severity = issue.IsError ? MarkerSeverity.Error : MarkerSeverity.Warning,
                Language = language ?? DiagnosticLanguages.Detect(file),
                Host = string.IsNullOrEmpty(host) ? DiagnosticLanguages.DetectHost(projectPath) : host,
                Phase = string.IsNullOrEmpty(phase) ? "构建" : phase,
                FilePath = file,
                Source = string.IsNullOrEmpty(file) ? "构建输出" : file,
                Line = lineNo,
                Column = column,
                Code = code,
                Message = message,
                ProjectPath = projectPath ?? string.Empty,
                Origin = "构建",
                Advice = BuildDiagnostics.Advice(issue),
                Details = text
            });
        }

        /// <summary>把异常/诊断转成适合复制给同事的一段文本。</summary>
        public static string Format(Diagnostic d)
        {
            if (d == null) return string.Empty;
            var sb = new StringBuilder();
            sb.AppendLine("[" + d.Severity + "] " + d.Language + " / " + d.Host + " / " + d.Phase);
            sb.AppendLine("位置: " + (string.IsNullOrEmpty(d.FilePath) ? "(无文件)" : d.FilePath)
                + (d.Line > 0 ? ":" + d.Line + (d.Column > 0 ? ":" + d.Column : string.Empty) : string.Empty));
            if (!string.IsNullOrEmpty(d.Code)) sb.AppendLine("代码: " + d.Code);
            sb.AppendLine("消息: " + d.Message);
            if (!string.IsNullOrEmpty(d.InnerException)) sb.AppendLine("内部异常:\n" + d.InnerException);
            if (!string.IsNullOrEmpty(d.StackTrace)) sb.AppendLine("栈:\n" + d.StackTrace);
            if (!string.IsNullOrEmpty(d.Advice)) sb.AppendLine("建议: " + d.Advice);
            if (d.RepeatCount > 1) sb.AppendLine("重复: " + d.RepeatCount + " 次");
            return sb.ToString();
        }

        public static string ExportMarkdown()
        {
            var list = Snapshot();
            var sb = new StringBuilder();
            sb.AppendLine("# FreePress 诊断报告");
            sb.AppendLine();
            sb.AppendLine("生成时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("总计：" + list.Count + " 条（错误 " + list.Count(d => d.Severity == MarkerSeverity.Error)
                + "，警告 " + list.Count(d => d.Severity == MarkerSeverity.Warning) + "）");
            sb.AppendLine();
            sb.AppendLine("| 时间 | 级别 | 语言 | 宿主 | 阶段 | 代码 | 位置 | 消息 |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|");
            foreach (Diagnostic d in list.OrderByDescending(d => d.TimestampUtc))
            {
                sb.Append("| ").Append(d.TimestampUtc.ToLocalTime().ToString("HH:mm:ss"))
                  .Append(" | ").Append(d.Severity)
                  .Append(" | ").Append(Escape(d.Language))
                  .Append(" | ").Append(Escape(d.Host))
                  .Append(" | ").Append(Escape(d.Phase))
                  .Append(" | ").Append(Escape(d.Code))
                  .Append(" | ").Append(Escape(string.IsNullOrEmpty(d.FilePath) ? "-" : d.FilePath + ":" + d.Line))
                  .Append(" | ").Append(Escape(d.Message))
                  .AppendLine(" |");
            }
            var detailed = list.Where(d => !string.IsNullOrEmpty(d.StackTrace) || !string.IsNullOrEmpty(d.InnerException)).ToList();
            if (detailed.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("## 详细栈");
                foreach (Diagnostic d in detailed)
                {
                    sb.AppendLine();
                    sb.AppendLine("### " + d.Language + " · " + d.Code + " · " + d.Message);
                    if (!string.IsNullOrEmpty(d.InnerException)) sb.AppendLine("内部异常：\n```\n" + d.InnerException + "\n```");
                    if (!string.IsNullOrEmpty(d.StackTrace)) sb.AppendLine("```\n" + d.StackTrace + "\n```");
                }
            }
            return sb.ToString();
        }

        private static void Normalize(Diagnostic d)
        {
            d.TimestampUtc = d.TimestampUtc == default(DateTime) ? DateTime.UtcNow : d.TimestampUtc;
            if (string.IsNullOrEmpty(d.Language)) d.Language = DiagnosticLanguages.Detect(d.FilePath);
            if (string.IsNullOrEmpty(d.Host)) d.Host = DiagnosticLanguages.DetectHost(d.ProjectPath);
            if (string.IsNullOrEmpty(d.Phase)) d.Phase = "运行";
            if (string.IsNullOrEmpty(d.Source)) d.Source = string.IsNullOrEmpty(d.FilePath) ? "诊断" : d.FilePath;
            if (d.RepeatCount <= 0) d.RepeatCount = 1;
            if (string.IsNullOrEmpty(d.Advice))
            {
                d.Advice = BuildDiagnostics.Advice(new BuildIssue { Code = d.Code, Message = d.Message });
            }
        }

        private static bool Same(Diagnostic a, Diagnostic b)
        {
            return string.Equals(a.FilePath ?? string.Empty, b.FilePath ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                && a.Line == b.Line
                && a.Column == b.Column
                && string.Equals(a.Code ?? string.Empty, b.Code ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                && string.Equals(a.Message ?? string.Empty, b.Message ?? string.Empty, StringComparison.Ordinal)
                && string.Equals(a.Host ?? string.Empty, b.Host ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        private static string Escape(string value)
        {
            return (value ?? string.Empty).Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
        }

        private static void RaiseChanged()
        {
            Action handler = Changed;
            if (handler != null)
            {
                try { handler(); } catch { }
            }
        }

        private static readonly Regex WithLocation = new Regex(
            @"^\s*(?<file>.+?)\((?<line>\d+)(?:,(?<col>\d+))?\)\s*:\s*(?<sev>fatal error|error|warning)\s*(?<code>[A-Za-z]{1,8}\d{2,8})?\s*:\s*(?<msg>.*)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex GccLocation = new Regex(
            @"^\s*(?<file>(?:[A-Za-z]:)?[^:]+?):(?<line>\d+)(?::(?<col>\d+))?:\s*(?<sev>fatal error|error|warning)\s*(?<code>[A-Za-z]{1,8}\d{2,8})?\s*:\s*(?<msg>.*)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex LinkerOnly = new Regex(
            @"^\s*(?<file>[^:]+\.(?:obj|lib))\s*:\s*(?<sev>fatal error|error|warning)\s+(?<code>LNK\d+)\s*:\s*(?<msg>.*)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex GenericOnly = new Regex(
            @"^\s*(?<sev>fatal error|error|warning)\s*(?<code>[A-Za-z]{1,8}\d{2,8})?\s*:\s*(?<msg>.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
    }
}
