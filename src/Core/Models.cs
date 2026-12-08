using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FreePress.Debugger.Core
{
    /// <summary>文件实际格式，按文件头判断，不完全相信扩展名。</summary>
    public enum LispFileKind
    {
        Unknown = 0,
        Lsp = 1,
        Fas = 2,
        Vlx = 3
    }

    public enum DiagnosticSeverity
    {
        Error = 0,
        Warning = 1,
        Info = 2
    }

    public enum LoadMode
    {
        Standard = 0,
        FormByForm = 1
    }

    public sealed class LispDiagnostic
    {
        public DiagnosticSeverity Severity { get; set; }
        public string Code { get; set; }
        public string Message { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public int EndLine { get; set; }
        public int EndColumn { get; set; }
        public string Suggestion { get; set; }

        /// <summary>与诊断相关的符号名（如 LSP100 的未知函数名），非语义诊断时可为 null。</summary>
        public string SymbolName { get; set; }

        public LispDiagnostic()
        {
            Code = string.Empty;
            Message = string.Empty;
            Suggestion = string.Empty;
            Line = 0;
            Column = 0;
            EndLine = 0;
            EndColumn = 0;
        }

        public string SeverityText
        {
            get
            {
                switch (Severity)
                {
                    case DiagnosticSeverity.Error: return "错误";
                    case DiagnosticSeverity.Warning: return "警告";
                    default: return "提示";
                }
            }
        }

        public string LocationText
        {
            get
            {
                if (Line <= 0)
                {
                    return "-";
                }

                return string.Format(CultureInfo.InvariantCulture, "{0}:{1}", Line, Math.Max(1, Column));
            }
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "[{0}] {1} ({2})", SeverityText, Message, LocationText);
        }
    }

    /// <summary>一个顶层表单，行号从 1 开始。</summary>
    public sealed class LispForm
    {
        public int Index { get; set; }
        public int StartLine { get; set; }
        public int StartColumn { get; set; }
        public int EndLine { get; set; }
        public int EndColumn { get; set; }
        public string Head { get; set; }
        public string Text { get; set; }
        public bool IsList { get; set; }

        public LispForm()
        {
            Head = string.Empty;
            Text = string.Empty;
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "#{0} 行 {1}: {2}", Index + 1, StartLine, Head);
        }
    }

    public sealed class LispFunctionInfo
    {
        public string Name { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public bool IsCommand { get; set; }

        public LispFunctionInfo()
        {
            Name = string.Empty;
        }
    }

    public sealed class LispCheckResult
    {
        public List<LispDiagnostic> Diagnostics { get; private set; }
        public List<LispForm> Forms { get; private set; }
        public List<LispFunctionInfo> Functions { get; private set; }
        public int LineCount { get; set; }
        public int TopLevelFormCount { get { return Forms.Count; } }

        public LispCheckResult()
        {
            Diagnostics = new List<LispDiagnostic>();
            Forms = new List<LispForm>();
            Functions = new List<LispFunctionInfo>();
        }

        public int ErrorCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Diagnostics.Count; i++)
                {
                    if (Diagnostics[i].Severity == DiagnosticSeverity.Error)
                    {
                        n++;
                    }
                }
                return n;
            }
        }

        public int WarningCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Diagnostics.Count; i++)
                {
                    if (Diagnostics[i].Severity == DiagnosticSeverity.Warning)
                    {
                        n++;
                    }
                }
                return n;
            }
        }

        public int InfoCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Diagnostics.Count; i++)
                {
                    if (Diagnostics[i].Severity == DiagnosticSeverity.Info)
                    {
                        n++;
                    }
                }
                return n;
            }
        }

        /// <summary>c: 开头的命令函数个数。</summary>
        public int CommandCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Functions.Count; i++)
                {
                    if (Functions[i].IsCommand)
                    {
                        n++;
                    }
                }
                return n;
            }
        }

        /// <summary>普通自定义函数个数（不含 c: 命令）。</summary>
        public int HelperCount { get { return Functions.Count - CommandCount; } }

        /// <summary>自定义函数统计文本，例如“48 个自定义函数（15 个命令 / 33 个函数）”。</summary>
        public string FunctionStatsText
        {
            get
            {
                return string.Format(CultureInfo.InvariantCulture, "{0} 个自定义函数（{1} 个命令 / {2} 个函数）",
                    Functions.Count, CommandCount, HelperCount);
            }
        }

        public bool HasErrors { get { return ErrorCount > 0; } }

        public string Summary
        {
            get
            {
                if (Diagnostics.Count == 0)
                {
                    return string.Format(CultureInfo.InvariantCulture, "检查通过：{0} 个顶层表单，{1}，未发现问题。",
                        Forms.Count, FunctionStatsText);
                }

                return string.Format(CultureInfo.InvariantCulture, "检查完成：{0} 个错误，{1} 个警告，{2} 个提示，{3} 个顶层表单，{4}。",
                    ErrorCount, WarningCount, InfoCount, Forms.Count, FunctionStatsText);
            }
        }
    }

    public sealed class LispModuleInfo
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public string EmbeddedName { get; set; }
        public long Offset { get; set; }
        public long Size { get; set; }
        public bool HasFasHeader { get; set; }
        public string FasVersion { get; set; }

        public LispModuleInfo()
        {
            Name = string.Empty;
            EmbeddedName = string.Empty;
            FasVersion = "FAS4";
        }
    }

    public sealed class LispFileInfo
    {
        public string Path { get; set; }
        public string FileName { get; set; }
        public string Extension { get; set; }
        public long Size { get; set; }
        public LispFileKind Kind { get; set; }
        public string EncodingName { get; set; }
        public bool HasBom { get; set; }
        public int LineCount { get; set; }
        public string Text { get; set; }
        public string FasVersion { get; set; }
        public List<int> FasHeaderValues { get; private set; }
        public string VlxVersion { get; set; }
        public List<LispModuleInfo> Modules { get; private set; }
        public List<string> VlxLoadList { get; private set; }
        public List<string> Notes { get; private set; }
        public LispCheckResult Check { get; set; }

        public LispFileInfo()
        {
            Path = string.Empty;
            FileName = string.Empty;
            Extension = string.Empty;
            EncodingName = string.Empty;
            Text = string.Empty;
            FasVersion = string.Empty;
            VlxVersion = string.Empty;
            FasHeaderValues = new List<int>();
            Modules = new List<LispModuleInfo>();
            VlxLoadList = new List<string>();
            Notes = new List<string>();
        }

        public bool IsText { get { return Kind == LispFileKind.Lsp; } }

        public string KindLabel
        {
            get
            {
                switch (Kind)
                {
                    case LispFileKind.Lsp: return "AutoLISP 源码";
                    case LispFileKind.Fas: return "FAS4 编译文件";
                    case LispFileKind.Vlx: return "VLX 应用程序包";
                    default: return "未知格式";
                }
            }
        }

        public string SizeText
        {
            get
            {
                if (Size < 1024)
                {
                    return Size.ToString(CultureInfo.InvariantCulture) + " 字节";
                }
                if (Size < 1024L * 1024L)
                {
                    return string.Format(CultureInfo.InvariantCulture, "{0:0.0} KB", Size / 1024.0);
                }
                return string.Format(CultureInfo.InvariantCulture, "{0:0.00} MB", Size / (1024.0 * 1024.0));
            }
        }

        public string FormatMismatchNote
        {
            get
            {
                string ext = (Extension ?? string.Empty).ToLowerInvariant();
                switch (Kind)
                {
                    case LispFileKind.Lsp:
                        return ext != ".lsp" && ext != ".lisp" && ext != ".mnl"
                            ? "扩展名不是 .lsp/.lisp/.mnl，但内容看起来是文本 LISP。"
                            : null;
                    case LispFileKind.Fas:
                        return ext != ".fas" ? "扩展名不是 .fas，但内容包含 FAS4 文件头。" : null;
                    case LispFileKind.Vlx:
                        return ext != ".vlx" ? "扩展名不是 .vlx，但内容包含 VRTLIB 文件头。" : null;
                    default:
                        return "无法识别的文件格式。";
                }
            }
        }
    }

    public sealed class LoadRequest
    {
        public string FilePath { get; set; }
        public LoadMode Mode { get; set; }
        public bool AllowSyntaxErrors { get; set; }
        public LispFileInfo FileInfo { get; set; }
        public LispCheckResult Check { get; set; }

        /// <summary>
        /// 已插入断点的源码。非空时按逐表单方式执行这份源码，行号与原文件保持一致。
        /// </summary>
        public string InstrumentedText { get; set; }

        /// <summary>
        /// 编辑器缓冲区内容（文件有未保存改动时使用）。
        /// CAD 侧把它写成临时脚本再加载，原文件不会被改动，行号与编辑器一致。
        /// </summary>
        public string BodyText { get; set; }

        /// <summary>本次调试使用的断点行号（1-based），仅用于日志和界面展示。</summary>
        public List<int> BreakpointLines { get; set; }

        public LoadRequest()
        {
            FilePath = string.Empty;
            InstrumentedText = string.Empty;
            BodyText = string.Empty;
            BreakpointLines = new List<int>();
        }
    }

    public sealed class LoadOutcome
    {
        public bool Success { get; set; }
        public LoadMode Mode { get; set; }
        public string FilePath { get; set; }
        public string RawMessage { get; set; }
        public string FriendlyMessage { get; set; }
        public string Suggestion { get; set; }
        public int FormsLoaded { get; set; }
        public int TotalForms { get; set; }
        public int? FormIndex { get; set; }
        public int? Line { get; set; }
        public int? Column { get; set; }
        public long ElapsedMs { get; set; }
        public string LastValue { get; set; }
        public List<string> Notes { get; private set; }
        /// <summary>用户是否在断点处点了“停止”。</summary>
        public bool Stopped { get; set; }

        public LoadOutcome()
        {
            FilePath = string.Empty;
            RawMessage = string.Empty;
            FriendlyMessage = string.Empty;
            Suggestion = string.Empty;
            LastValue = string.Empty;
            Notes = new List<string>();
        }

        public string Summary
        {
            get
            {
                if (Success)
                {
                    if (FormsLoaded > 0 || Mode == LoadMode.FormByForm)
                    {
                        return string.Format(CultureInfo.InvariantCulture,
                            "加载成功（{0}，{1} ms），执行了 {2} 个顶层表单。",
                            Mode == LoadMode.FormByForm ? "逐表单调试" : "标准 load", ElapsedMs, FormsLoaded);
                    }

                    return string.Format(CultureInfo.InvariantCulture,
                        "加载成功（{0}，{1} ms）。",
                        Mode == LoadMode.Standard ? "标准 load" : "逐表单调试", ElapsedMs);
                }

                if (Line.HasValue)
                {
                    return string.Format(CultureInfo.InvariantCulture,
                        "加载失败（{0}，{1} ms）：{2}第 {3} 行：{4}",
                        Mode == LoadMode.FormByForm ? "逐表单调试" : "标准 load", ElapsedMs,
                        FormIndex.HasValue ? "顶层表单 #" + (FormIndex.Value + 1).ToString(CultureInfo.InvariantCulture) + "，" : string.Empty,
                        Line.Value, FriendlyMessage);
                }

                return string.Format(CultureInfo.InvariantCulture,
                    "加载失败（{0}，{1} ms）：{2}",
                    Mode == LoadMode.FormByForm ? "逐表单调试" : "标准 load", ElapsedMs, FriendlyMessage);
            }
        }
    }

    internal static class TextUtil
    {
        public static string Truncate(string value, int max)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= max)
            {
                return value ?? string.Empty;
            }
            return value.Substring(0, max) + "...";
        }

        public static string OneLine(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }
            StringBuilder sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\r' || c == '\n' || c == '\t')
                {
                    sb.Append(' ');
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }
    }
}
