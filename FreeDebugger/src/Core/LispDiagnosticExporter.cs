using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace FreePress.LispDebugger.Core
{
    /// <summary>
    /// 把检查/运行/编译结果写成 AI 工具可直接读取的文件。
    ///
    /// 输出位置：优先使用工作区目录，否则使用源码所在目录下的 .lispide 子目录。
    ///   .lispide/diagnostics.json  —— 最近一次结果（结构化，AI 直接解析）
    ///   .lispide/diagnostics.txt   —— 最近一次结果（gcc 风格，一行一条）
    ///   .lispide/history.jsonl     —— 每次结果追加一行（便于 AI 看时间线）
    /// </summary>
    public static class LispDiagnosticExporter
    {
        public const string FolderName = ".lispide";
        public const string JsonFileName = "diagnostics.json";
        public const string TextFileName = "diagnostics.txt";
        public const string HistoryFileName = "history.jsonl";

        public sealed class ReportInfo
        {
            public string Folder { get; set; }
            public string JsonPath { get; set; }
            public string TextPath { get; set; }
            public string HistoryPath { get; set; }
            public int ErrorCount { get; set; }
            public int WarningCount { get; set; }

            public ReportInfo()
            {
                Folder = string.Empty;
                JsonPath = string.Empty;
                TextPath = string.Empty;
                HistoryPath = string.Empty;
            }
        }

        /// <summary>确定报告目录：优先工作区，其次源码目录。</summary>
        public static string ResolveFolder(string workspaceFolder, string filePath)
        {
            string root = workspaceFolder;
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                root = string.IsNullOrEmpty(filePath) ? string.Empty : Path.GetDirectoryName(filePath);
            }

            if (string.IsNullOrEmpty(root))
            {
                return string.Empty;
            }

            return Path.Combine(root, FolderName);
        }

        public static ReportInfo Write(string workspaceFolder, string filePath,
            IEnumerable<LispDiagnostic> diagnostics, string phase, string message)
        {
            ReportInfo info = new ReportInfo();
            string folder = ResolveFolder(workspaceFolder, filePath);
            if (string.IsNullOrEmpty(folder))
            {
                return info;
            }

            List<LispDiagnostic> list = new List<LispDiagnostic>();
            if (diagnostics != null)
            {
                foreach (LispDiagnostic diagnostic in diagnostics)
                {
                    if (diagnostic != null)
                    {
                        list.Add(diagnostic);
                    }
                }
            }

            int errors = 0;
            int warnings = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Severity == DiagnosticSeverity.Error) errors++;
                else if (list[i].Severity == DiagnosticSeverity.Warning) warnings++;
            }

            info.Folder = folder;
            info.JsonPath = Path.Combine(folder, JsonFileName);
            info.TextPath = Path.Combine(folder, TextFileName);
            info.HistoryPath = Path.Combine(folder, HistoryFileName);
            info.ErrorCount = errors;
            info.WarningCount = warnings;

            try
            {
                if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                string json = BuildJson(filePath, list, phase, message, errors, warnings);
                File.WriteAllText(info.JsonPath, json, new UTF8Encoding(false));
                File.WriteAllText(info.TextPath, BuildCompilerStyle(filePath, list, phase, message), new UTF8Encoding(false));

                string historyLine = BuildJson(filePath, list, phase, message, errors, warnings)
                    .Replace("\r", " ").Replace("\n", " ");
                File.AppendAllText(info.HistoryPath, historyLine + "\n", new UTF8Encoding(false));
            }
            catch (Exception)
            {
                // 报告写入失败不能影响 IDE 主流程。
            }

            return info;
        }

        /// <summary>gcc / MSBuild 风格，AI 和命令行工具最容易解析。</summary>
        public static string BuildCompilerStyle(string filePath, IEnumerable<LispDiagnostic> diagnostics,
            string phase, string message)
        {
            StringBuilder sb = new StringBuilder();
            string path = filePath ?? string.Empty;

            if (!string.IsNullOrEmpty(message))
            {
                sb.AppendLine("PHASE " + (phase ?? "check") + ": " + OneLine(message));
            }

            if (diagnostics != null)
            {
                foreach (LispDiagnostic diagnostic in diagnostics)
                {
                    if (diagnostic == null)
                    {
                        continue;
                    }

                    sb.Append(path);
                    sb.Append(':');
                    sb.Append(diagnostic.Line.ToString(CultureInfo.InvariantCulture));
                    sb.Append(':');
                    sb.Append(Math.Max(1, diagnostic.Column).ToString(CultureInfo.InvariantCulture));
                    sb.Append(": ");
                    sb.Append(diagnostic.Severity == DiagnosticSeverity.Error ? "error"
                        : diagnostic.Severity == DiagnosticSeverity.Warning ? "warning" : "info");
                    if (!string.IsNullOrEmpty(diagnostic.Code))
                    {
                        sb.Append(' ');
                        sb.Append(diagnostic.Code);
                    }
                    sb.Append(": ");
                    sb.Append(OneLine(diagnostic.Message));
                    if (!string.IsNullOrEmpty(diagnostic.Suggestion))
                    {
                        sb.Append(" | ");
                        sb.Append(OneLine(diagnostic.Suggestion));
                    }
                    sb.AppendLine();
                }
            }

            return sb.ToString();
        }

        public static string BuildJson(string filePath, IList<LispDiagnostic> diagnostics,
            string phase, string message, int errors, int warnings)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"tool\": \"FreeLispDebugger\",");
            sb.AppendLine("  \"schemaVersion\": 1,");
            sb.AppendLine("  \"generatedAt\": \"" + Escape(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)) + "\",");
            sb.AppendLine("  \"phase\": \"" + Escape(phase ?? "check") + "\",");
            sb.AppendLine("  \"file\": \"" + Escape(filePath ?? string.Empty) + "\",");
            sb.AppendLine("  \"summary\": { \"errors\": " + errors.ToString(CultureInfo.InvariantCulture)
                + ", \"warnings\": " + warnings.ToString(CultureInfo.InvariantCulture)
                + ", \"total\": " + diagnostics.Count.ToString(CultureInfo.InvariantCulture) + " },");
            sb.AppendLine("  \"message\": \"" + Escape(message ?? string.Empty) + "\",");
            sb.AppendLine("  \"diagnostics\": [");

            for (int i = 0; i < diagnostics.Count; i++)
            {
                LispDiagnostic diagnostic = diagnostics[i];
                sb.Append("    {");
                sb.Append("\"severity\": \"" + SeverityText(diagnostic.Severity) + "\", ");
                sb.Append("\"code\": \"" + Escape(diagnostic.Code) + "\", ");
                sb.Append("\"message\": \"" + Escape(diagnostic.Message) + "\", ");
                sb.Append("\"line\": " + diagnostic.Line.ToString(CultureInfo.InvariantCulture) + ", ");
                sb.Append("\"column\": " + Math.Max(1, diagnostic.Column).ToString(CultureInfo.InvariantCulture) + ", ");
                sb.Append("\"endLine\": " + Math.Max(diagnostic.Line, diagnostic.EndLine).ToString(CultureInfo.InvariantCulture) + ", ");
                sb.Append("\"endColumn\": " + Math.Max(1, diagnostic.EndColumn).ToString(CultureInfo.InvariantCulture) + ", ");
                sb.Append("\"suggestion\": \"" + Escape(diagnostic.Suggestion) + "\"");
                sb.Append("}");
                if (i < diagnostics.Count - 1)
                {
                    sb.Append(',');
                }
                sb.AppendLine();
            }

            sb.AppendLine("  ]");
            sb.AppendLine("}");
            return sb.ToString();
        }

        /// <summary>供“复制给 AI”菜单使用：带文件、行、列、错误码的纯文本。</summary>
        public static string BuildAiPrompt(string filePath, IList<LispDiagnostic> diagnostics, string message)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("以下是 AutoLISP IDE 输出的诊断信息，请直接定位并修复这些问题：");
            sb.AppendLine("文件：" + (filePath ?? string.Empty));
            if (!string.IsNullOrEmpty(message))
            {
                sb.AppendLine("附加信息：" + OneLine(message));
            }
            sb.AppendLine();

            if (diagnostics != null)
            {
                for (int i = 0; i < diagnostics.Count; i++)
                {
                    LispDiagnostic diagnostic = diagnostics[i];
                    sb.AppendFormat(CultureInfo.InvariantCulture, "{0}:{1}:{2}: {3} {4}: {5}",
                        filePath, diagnostic.Line, Math.Max(1, diagnostic.Column),
                        SeverityText(diagnostic.Severity), diagnostic.Code, diagnostic.Message);
                    if (!string.IsNullOrEmpty(diagnostic.Suggestion))
                    {
                        sb.Append("（建议：" + diagnostic.Suggestion + "）");
                    }
                    sb.AppendLine();
                }
            }

            return sb.ToString();
        }

        private static string SeverityText(DiagnosticSeverity severity)
        {
            switch (severity)
            {
                case DiagnosticSeverity.Error: return "error";
                case DiagnosticSeverity.Warning: return "warning";
                default: return "info";
            }
        }

        private static string OneLine(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
        }

        private static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder(value.Length + 8);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
