using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using FreePress.Debugger.Core;

namespace FreePressIde.Lisp
{
    /// <summary>
    /// 一条来自 CAD 的运行期错误。除了消息本身，还带上"哪个文件哪一行、当时在跑什么命令、
    /// 调用链是什么"，编辑器据此可以直接跳到出错行，而不是只弹一句红字。
    /// </summary>
    public sealed class CadRuntimeIssue
    {
        public DateTime TimeUtc { get; set; }
        public string Source { get; set; }
        public string Message { get; set; }
        public string FilePath { get; set; }
        public int Line { get; set; }
        public string Command { get; set; }
        public string Stack { get; set; }

        /// <summary>针对该错误的修复建议（由错误解释器生成）。</summary>
        public string Suggestion { get; set; }

        public CadRuntimeIssue()
        {
            Source = string.Empty;
            Message = string.Empty;
            FilePath = string.Empty;
            Command = string.Empty;
            Stack = string.Empty;
            Suggestion = string.Empty;
        }

        public string FileName
        {
            get
            {
                if (string.IsNullOrEmpty(FilePath))
                {
                    return string.Empty;
                }
                try
                {
                    return Path.GetFileName(FilePath);
                }
                catch (Exception)
                {
                    return FilePath;
                }
            }
        }

        /// <summary>列表里显示的一行文本：时间 [来源] 消息 (文件:行)。</summary>
        public string ToDisplayLine()
        {
            string where = string.Empty;
            if (!string.IsNullOrEmpty(FilePath))
            {
                where = " (" + FileName
                    + (Line > 0 ? ":" + Line.ToString(CultureInfo.InvariantCulture) : string.Empty) + ")";
            }
            string command = string.IsNullOrEmpty(Command) ? string.Empty : " [命令 " + Command + "]";
            return TimeUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)
                + "  [" + Source + "] " + Message + where + command;
        }

        /// <summary>复制到剪贴板的完整描述：消息 + 位置 + 建议 + 调用栈。</summary>
        public string ToDetailText()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append('[').Append(Source).Append("] ").Append(Message);
            if (!string.IsNullOrEmpty(FilePath))
            {
                sb.Append("\n位置：").Append(FilePath);
                if (Line > 0)
                {
                    sb.Append(':').Append(Line.ToString(CultureInfo.InvariantCulture));
                }
            }
            if (!string.IsNullOrEmpty(Command))
            {
                sb.Append("\n命令：").Append(Command);
            }
            if (!string.IsNullOrEmpty(Suggestion))
            {
                sb.Append("\n建议：").Append(Suggestion);
            }
            if (!string.IsNullOrEmpty(Stack))
            {
                sb.Append("\n调用栈：\n").Append(Stack);
            }
            return sb.ToString();
        }

        /// <summary>调用栈最内层的位置（没有调用栈时退回错误本身的位置）。</summary>
        public bool TryGetInnermostLocation(out string file, out int line)
        {
            file = FilePath;
            line = Line;
            if (!string.IsNullOrEmpty(Stack))
            {
                Match match = Regex.Match(Stack, @"\((?<file>.+?):(?<line>\d+)\)");
                if (match.Success)
                {
                    int parsed;
                    if (int.TryParse(match.Groups["line"].Value, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out parsed) && parsed > 0)
                    {
                        file = match.Groups["file"].Value;
                        line = parsed;
                        return true;
                    }
                }
            }
            return line > 0 && !string.IsNullOrEmpty(file);
        }
    }

    /// <summary>
    /// 运行期错误中心：轮询文件桥里 CAD 写出的 err_*.txt / dbg_*.txt，
    /// 去重后以事件形式交给界面。CAD 进程里的断点暂停窗口是模态的，
    /// 这条通道保证即使暂停发生在 CAD 里，IDE 也能同步看到命中记录与变量值。
    /// </summary>
    public sealed class CadErrorCenter
    {
        private Thread _thread;
        private volatile bool _running;
        private string _lastSignature = string.Empty;
        private DateTime _lastRaiseUtc = DateTime.MinValue;
        private int _raised;

        /// <summary>轮询间隔（毫秒）。</summary>
        public int PollIntervalMs { get; set; }

        /// <summary>错误到达（可能在后台线程触发，界面需自行切回 UI 线程）。</summary>
        public event Action<CadRuntimeIssue> IssueArrived;

        /// <summary>调试记录到达：断点命中、单步、日志断点、执行轨迹摘要。</summary>
        public event Action<string> DebugRecordArrived;

        public bool IsRunning
        {
            get { return _running; }
        }

        /// <summary>本次会话累计上报的错误条数。</summary>
        public int RaisedCount
        {
            get { return _raised; }
        }

        public CadErrorCenter()
        {
            PollIntervalMs = 700;
        }

        public void Start()
        {
            if (_running)
            {
                return;
            }

            _running = true;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "FreePress.CadErrorCenter";
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            _thread = null;
        }

        private void Loop()
        {
            while (_running)
            {
                try
                {
                    PollOnce();
                }
                catch (Exception)
                {
                    // 轮询失败（目录被清理、文件被占用）不应影响编辑器。
                }

                int wait = PollIntervalMs > 0 ? PollIntervalMs : 700;
                for (int i = 0; i < wait / 100 && _running; i++)
                {
                    Thread.Sleep(100);
                }
            }
        }

        /// <summary>
        /// 取一批桥里的记录并分发。返回本次新产生的错误条数，便于自测。
        /// </summary>
        public int PollOnce()
        {
            int produced = 0;

            List<LispBridge.RuntimeErrorRecord> errors = LispBridge.ReadRuntimeErrors();
            for (int i = 0; i < errors.Count; i++)
            {
                CadRuntimeIssue issue = FromRecord(errors[i]);
                if (issue == null)
                {
                    continue;
                }

                string signature = issue.Source + "|" + issue.Message + "|" + issue.FilePath + "|"
                    + issue.Line.ToString(CultureInfo.InvariantCulture);
                if (string.Equals(signature, _lastSignature, StringComparison.Ordinal)
                    && (DateTime.UtcNow - _lastRaiseUtc).TotalSeconds < 2)
                {
                    continue;
                }
                _lastSignature = signature;
                _lastRaiseUtc = DateTime.UtcNow;
                _raised++;
                produced++;

                Action<CadRuntimeIssue> handler = IssueArrived;
                if (handler != null)
                {
                    handler(issue);
                }
            }

            List<string> events = LispBridge.ReadDebugEvents();
            for (int i = 0; i < events.Count; i++)
            {
                string text = events[i];
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                // 错误本身已经由 err_*.txt 上报过，调试事件里只保留断点/轨迹类记录，避免同一条显示两遍。
                if (text.StartsWith("[AutoLISP]", StringComparison.Ordinal)
                    || text.StartsWith("[.NET]", StringComparison.Ordinal)
                    || text.StartsWith("[命令]", StringComparison.Ordinal))
                {
                    continue;
                }

                Action<string> handler = DebugRecordArrived;
                if (handler != null)
                {
                    handler(text);
                }
            }

            return produced;
        }

        /// <summary>把桥记录转换成界面条目，并补上修复建议。</summary>
        public static CadRuntimeIssue FromRecord(LispBridge.RuntimeErrorRecord record)
        {
            if (record == null)
            {
                return null;
            }

            CadRuntimeIssue issue = new CadRuntimeIssue();
            issue.TimeUtc = record.TimestampUtc == default(DateTime) ? DateTime.UtcNow : record.TimestampUtc;
            issue.Source = string.IsNullOrEmpty(record.Source) ? "AutoLISP" : record.Source;
            issue.Message = record.Message ?? string.Empty;
            issue.FilePath = record.FilePath ?? string.Empty;
            issue.Line = record.Line;
            issue.Command = record.Command ?? string.Empty;
            issue.Stack = record.Stack ?? string.Empty;

            try
            {
                var explanation = LispErrorExplainer.Explain(issue.Message);
                if (explanation != null)
                {
                    issue.Suggestion = explanation.Suggestion ?? string.Empty;
                }
            }
            catch (Exception)
            {
                // 解释器失败不影响错误本身的展示。
            }

            return issue;
        }
    }
}
