using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FreePress.Debugger.Core
{
    /// <summary>
    /// 一次运行期错误的"现场快照"。
    ///
    /// AutoLISP 报错时只有一句错误消息：没有行号、没有调用栈、更没有"出错那一刻变量是什么值"。
    /// 等用户回头去翻代码，现场早就没了。所以错误一上报就立刻把能拿到的信息固化下来：
    ///
    ///   - 位置（文件/行）：优先用 *error* 自带的，其次用插桩轨迹的最后一条；
    ///   - 调用栈：调试会话里由 __freelsp_frame 维护；
    ///   - 变量：插桩在每一行都会带出当前作用域的变量值，取最后一条就是出错现场；
    ///   - 上下文：命令名、文档名、CAD 平台、ERRNO。
    ///
    /// 快照本身不依赖任何 CAD 类型，方便自测、也方便整个对象换个宿主展示。
    /// 最近一次快照留在 <see cref="Last"/>，IDE 没连上时用户也能用命令看。
    /// </summary>
    public sealed class CadErrorSnapshot
    {
        /// <summary>最近一次错误的快照（没有则为 null）。</summary>
        public static CadErrorSnapshot Last { get; private set; }

        /// <summary>本次会话累计的错误条数。</summary>
        public static int TotalCount { get; private set; }

        public DateTime Time { get; set; }
        public string Source { get; set; }
        public string Message { get; set; }
        public string Category { get; set; }
        public string FriendlyMessage { get; set; }
        public string Suggestion { get; set; }
        public string FilePath { get; set; }
        public int Line { get; set; }
        public string Command { get; set; }
        public string Stack { get; set; }
        public string DocumentName { get; set; }
        public string Product { get; set; }
        public int ErrNo { get; set; }

        /// <summary>出错现场的变量（来自插桩轨迹的最后一条）。</summary>
        public List<LispVariable> Variables { get; set; }

        /// <summary>出错前最后执行过的若干条语句。</summary>
        public List<LispTraceRecord> RecentTrace { get; set; }

        public CadErrorSnapshot()
        {
            Time = DateTime.Now;
            Source = string.Empty;
            Message = string.Empty;
            Category = string.Empty;
            FriendlyMessage = string.Empty;
            Suggestion = string.Empty;
            FilePath = string.Empty;
            Command = string.Empty;
            Stack = string.Empty;
            DocumentName = string.Empty;
            Product = string.Empty;
            Variables = new List<LispVariable>();
            RecentTrace = new List<LispTraceRecord>();
        }

        /// <summary>是否有可用来"跳转"的位置。</summary>
        public bool HasLocation
        {
            get { return !string.IsNullOrEmpty(FilePath) && Line > 0; }
        }

        /// <summary>记下这次快照（同时累加计数）。</summary>
        public static CadErrorSnapshot Record(CadErrorSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return null;
            }

            TotalCount++;
            Last = snapshot;
            return snapshot;
        }

        /// <summary>清空"最近一次错误"，一般只在会话开始时调用。</summary>
        public static void Clear()
        {
            Last = null;
            TotalCount = 0;
        }

        /// <summary>一行摘要，用于命令行提示：出错位置 + 一句话原因。</summary>
        public string ToSummary()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("[").Append(string.IsNullOrEmpty(Source) ? "错误" : Source).Append("] ");

            string reason = string.IsNullOrEmpty(FriendlyMessage) ? Message : FriendlyMessage;
            sb.Append(reason ?? string.Empty);

            if (HasLocation)
            {
                sb.Append("　@ ").Append(FilePath).Append(':')
                  .Append(Line.ToString(CultureInfo.InvariantCulture));
            }
            else if (!string.IsNullOrEmpty(FilePath))
            {
                sb.Append("　@ ").Append(FilePath);
            }

            if (!string.IsNullOrEmpty(Command))
            {
                sb.Append("　[命令 ").Append(Command).Append("]");
            }
            return sb.ToString();
        }

        /// <summary>完整的多行报告：命令行里直接看、也用来写日志/写文件桥。</summary>
        public string ToText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("时间      ：" + Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine("来源      ：" + Source);
            sb.AppendLine("错误      ：" + Message);
            if (!string.IsNullOrEmpty(Category))
            {
                sb.AppendLine("分类      ：" + Category);
            }
            if (!string.IsNullOrEmpty(FriendlyMessage)
                && !string.Equals(FriendlyMessage, Message, StringComparison.Ordinal))
            {
                sb.AppendLine("说明      ：" + FriendlyMessage);
            }
            if (!string.IsNullOrEmpty(Suggestion))
            {
                sb.AppendLine("建议      ：" + Suggestion);
            }

            sb.AppendLine("位置      ：" + (HasLocation
                ? FilePath + ":" + Line.ToString(CultureInfo.InvariantCulture)
                : (string.IsNullOrEmpty(FilePath) ? "（未知）" : FilePath)));

            if (!string.IsNullOrEmpty(Command))
            {
                sb.AppendLine("命令      ：" + Command);
            }
            if (!string.IsNullOrEmpty(DocumentName))
            {
                sb.AppendLine("图纸      ：" + DocumentName);
            }
            if (!string.IsNullOrEmpty(Product))
            {
                sb.AppendLine("平台      ：" + Product);
            }
            if (ErrNo != 0)
            {
                sb.AppendLine("ERRNO     ：" + ErrNo.ToString(CultureInfo.InvariantCulture));
            }

            if (Variables != null && Variables.Count > 0)
            {
                sb.AppendLine("现场变量  ：");
                for (int i = 0; i < Variables.Count; i++)
                {
                    sb.AppendLine("  " + Variables[i]);
                }
            }

            if (!string.IsNullOrEmpty(Stack))
            {
                sb.AppendLine("调用栈    ：");
                string[] lines = Stack.Replace("\r\n", "\n").Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].Trim().Length == 0)
                    {
                        continue;
                    }
                    sb.AppendLine("  " + lines[i].Trim());
                }
            }

            if (RecentTrace != null && RecentTrace.Count > 0)
            {
                sb.AppendLine("最近执行  ：");
                for (int i = 0; i < RecentTrace.Count; i++)
                {
                    sb.AppendLine("  " + RecentTrace[i].Text);
                }
            }
            return sb.ToString();
        }
    }
}
