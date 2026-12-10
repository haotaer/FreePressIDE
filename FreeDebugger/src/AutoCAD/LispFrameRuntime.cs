using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FreePress.Debugger.AutoCAD
{
    /// <summary>
    /// AutoLISP 运行期调用栈。
    ///
    /// AutoLISP 报错只给一句话（"参数类型错误" "no function definition: XXX"），
    /// 既没有行号也没有调用链。插桩后的源码会在每个函数体入口先执行
    /// (__freelsp_frame "文件" 行 "函数名" 起始行 结束行)，
    /// 本类据此维护一个"当前正在执行的函数"栈：
    ///
    ///   · 入栈：执行到 __freelsp_frame；
    ///   · 剪枝：每条执行轨迹/断点都带着当前行号，若栈顶函数的行区间不包含这个行号，
    ///           说明已经从该函数返回，逐层弹出，直到某层函数确实覆盖当前行；
    ///   · 清空：每个顶层表单开始前清空（表单之间不存在调用关系）。
    ///
    /// 这样即使 AutoLISP 没有"函数返回"钩子，栈也能在任意一条语句处保持正确，
    /// 报错时就能给出"哪条语句、在哪个函数里、由谁调用"的现场。
    /// </summary>
    public static class LispFrameRuntime
    {
        /// <summary>函数体入口的帧注册函数名，必须与插桩器一致。</summary>
        public const string FunctionName = "__freelsp_frame";

        /// <summary>关闭时帧调用直接返回，不影响正常加载速度。</summary>
        public static bool Enabled { get; set; }

        /// <summary>保留的最大层数：递归很深时只留最近的若干层，避免拖慢被调试代码。</summary>
        public const int MaxDepth = 64;

        /// <summary>上报调用栈时最多列出的层数。</summary>
        public const int MaxReportedFrames = 12;

        private struct Frame
        {
            public string File;
            public int StartLine;
            public int EndLine;
            /// <summary>该层最近一次执行到的行：最内层是出错行，外层是调用下一层的那一行。</summary>
            public int LastLine;
            public string Name;
        }

        private static readonly List<Frame> _frames = new List<Frame>();

        public static int Depth
        {
            get { return _frames.Count; }
        }

        public static void Reset()
        {
            _frames.Clear();
        }

        /// <summary>开始一个新的顶层表单：表单之间没有调用关系，栈必须清空。</summary>
        public static void BeginTopLevel(string file, int line)
        {
            _frames.Clear();
        }

        private static string Normalize(string path)
        {
            return string.IsNullOrEmpty(path) ? string.Empty : path.Replace('\\', '/');
        }

        /// <summary>
        /// 用"当前执行到的行"校正调用栈：栈顶函数不覆盖这一行就说明已经返回。
        /// 每条执行轨迹/断点都会调用一次，代价是一次字符串比较加少量出栈。
        /// </summary>
        public static void Observe(string filePath, int line)
        {
            if (_frames.Count == 0)
            {
                return;
            }

            string file = Normalize(filePath);
            while (_frames.Count > 0)
            {
                Frame top = _frames[_frames.Count - 1];
                bool sameFile = string.Equals(top.File, file, StringComparison.OrdinalIgnoreCase);
                if (sameFile && line >= top.StartLine && line <= top.EndLine)
                {
                    top.LastLine = line;
                    _frames[_frames.Count - 1] = top;
                    break;
                }
                _frames.RemoveAt(_frames.Count - 1);
            }
        }

        /// <summary>当前最内层函数名；没有帧时返回空字符串。</summary>
        public static string CurrentFunction
        {
            get
            {
                if (_frames.Count == 0)
                {
                    return string.Empty;
                }
                return _frames[_frames.Count - 1].Name ?? string.Empty;
            }
        }

        /// <summary>
        /// 把调用栈格式化成文本：第一行是最内层（出错处），逐层向外。
        /// 每行形如 <c>DRAW  (D:/proj/draw.lsp:42)</c>，可直接在编辑器里定位。
        /// </summary>
        public static string DescribeStack()
        {
            return DescribeStack(MaxReportedFrames);
        }

        public static string DescribeStack(int maxFrames)
        {
            if (_frames.Count == 0)
            {
                return string.Empty;
            }

            int limit = maxFrames <= 0 ? MaxReportedFrames : maxFrames;
            StringBuilder sb = new StringBuilder();
            int shown = 0;
            for (int i = _frames.Count - 1; i >= 0 && shown < limit; i--, shown++)
            {
                Frame frame = _frames[i];
                if (sb.Length > 0)
                {
                    sb.Append('\n');
                }
                sb.Append(string.IsNullOrEmpty(frame.Name) ? "<匿名函数>" : frame.Name);
                sb.Append("  (").Append(frame.File).Append(':')
                  .Append((frame.LastLine > 0 ? frame.LastLine : frame.StartLine)
                      .ToString(CultureInfo.InvariantCulture)).Append(')');
            }
            if (_frames.Count > shown)
            {
                sb.Append("\n… 另有 ")
                  .Append((_frames.Count - shown).ToString(CultureInfo.InvariantCulture))
                  .Append(" 层");
            }
            return sb.ToString();
        }

        /// <summary>
        /// 取当前最内层帧最近执行到的位置。调试会话出错时用它把“顶层表单起始行”
        /// 收窄到真正出错的语句行；没有帧时返回 false。
        /// </summary>
        public static bool TryGetTopLocation(out string filePath, out int line)
        {
            filePath = string.Empty;
            line = 0;
            if (_frames.Count == 0)
            {
                return false;
            }

            Frame top = _frames[_frames.Count - 1];
            filePath = top.File ?? string.Empty;
            line = top.LastLine > 0 ? top.LastLine : top.StartLine;
            return line > 0;
        }

        /// <summary>
        /// 插桩调用：(__freelsp_frame "文件" 行 "函数名" 起始行 结束行)
        /// 参数不足时按"文件/行/函数名"宽松处理，起始行用当前行、结束行用文件末尾。
        /// </summary>
        [LispFunction(FunctionName)]
        public static ResultBuffer EnterFrame(ResultBuffer args)
        {
            if (!Enabled || args == null)
            {
                return null;
            }

            TypedValue[] values = args.AsArray();
            if (values == null || values.Length < 3)
            {
                return null;
            }

            Frame frame = new Frame();
            frame.File = Normalize(Convert.ToString(values[0].Value, CultureInfo.InvariantCulture));
            frame.Name = Convert.ToString(values[2].Value, CultureInfo.InvariantCulture) ?? string.Empty;
            frame.StartLine = ToInt(values[1].Value, 0);
            frame.LastLine = frame.StartLine;
            frame.EndLine = values.Length > 4 ? ToInt(values[4].Value, int.MaxValue) : int.MaxValue;
            if (frame.EndLine < frame.StartLine)
            {
                frame.EndLine = int.MaxValue;
            }

            // 递归调用会让栈无限增长：超过上限就丢掉最外层，保留离出错点最近的调用。
            if (_frames.Count >= MaxDepth)
            {
                _frames.RemoveAt(0);
            }
            _frames.Add(frame);
            return null;
        }

        private static int ToInt(object value, int fallback)
        {
            if (value == null)
            {
                return fallback;
            }
            int parsed;
            if (int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }
            return fallback;
        }

        /// <summary>
        /// 从调用栈文本里取出最内层的位置（文件、行），用于错误定位。
        /// 文本由 <see cref="DescribeStack()"/> 生成。
        /// </summary>
        public static bool TryParseFirstLocation(string stack, out string file, out int line)
        {
            file = string.Empty;
            line = 0;
            if (string.IsNullOrEmpty(stack))
            {
                return false;
            }

            Match match = Regex.Match(stack, @"\((?<file>.+?):(?<line>\d+)\)");
            if (!match.Success)
            {
                return false;
            }
            file = match.Groups["file"].Value;
            int.TryParse(match.Groups["line"].Value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out line);
            return line > 0;
        }
    }
}
