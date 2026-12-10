using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace FreePressIde.Debug
{
    /// <summary>断点信息。</summary>
    public class BreakpointSpec
    {
        public string File;
        public int Line;
        public bool Verified;
        public int Id;
        public override string ToString() => File + ":" + Line;
    }

    /// <summary>带属性的断点参数（condition 条件 / hitCount 命中计数 / logMessage 日志断点）。</summary>
    public class BreakpointArg
    {
        public int Line;
        public string Condition;    // 条件表达式，如 "i == 3"
        public string HitCount;     // 命中次数，如 "5" / "> 3" / "% 2"
        public string LogMessage;   // 日志断点：命中打印该消息（不中断）
        public bool IsLogOnly => !string.IsNullOrEmpty(LogMessage);
    }

    /// <summary>停止事件参数（断点命中 / 单步完成 / 异常）。</summary>
    public class DebugStopEventArgs : EventArgs
    {
        public string Reason;
        public int ThreadId;
        public string File;
        public int Line;
        public string FrameName;

        /// <summary>reason == "exception" 时的异常描述（类型 + 消息），供"运行期错误"页直接显示。</summary>
        public string ExceptionText;

        /// <summary>DAP exceptionInfo 给出的完整调用栈（可能为 null），比当前位置多了内层帧。</summary>
        public string ExceptionStack;

        /// <summary>内部异常链（ToString 形式），没有则为空。</summary>
        public string ExceptionInner;

        /// <summary>true 表示这是异常中断，不是断点/单步。</summary>
        public bool IsException
        {
            get { return string.Equals(Reason, "exception", StringComparison.OrdinalIgnoreCase); }
        }
    }

    /// <summary>调用栈帧。</summary>
    public class StackFrameInfo
    {
        public int Id;
        public string Name;
        public string File;
        public int Line;
        public override string ToString() => Name + "  " + File + ":" + Line;
    }

    /// <summary>局部变量。</summary>
    public class VariableInfo
    {
        public string Name;
        public string Value;
        public string Type;
        public int VariablesReference;
        public bool HasChildren => VariablesReference != 0;
        public override string ToString() => Name + " = " + Value;
    }

    /// <summary>
    /// C# 断点单步调试客户端：通过 netcoredbg（MIT，DAP 协议）调试 .NET Core 程序。
    /// 用 net9 Process 管道驱动（net48 的 RedirectStandardInput 存在 EOF 缺陷，IDE 已迁 net9，可正常工作）。
    /// </summary>
    public sealed class CSharpDebugger : IDisposable
    {
        /// <summary>
        /// netcoredbg 路径：优先程序集同目录打包的副本，其次 packages 里的真源。
        /// ★ 2026-10-27 真源从 D:\FreePress\DLL\netcoredbg 迁到 D:\FreePressProjects\packages\netcoredbg.3.2.0。
        ///   DLL\ 是 CAD/UG 的运行期部署目录，netcoredbg 只被 IDE 当作子进程拉起，
        ///   与 acad.exe / NX 的加载集合毫无关系，放在那里会被误算成 CAD 依赖且重复两份（约 15.6MB）。
        /// </summary>
        private static string NetcoredbgPath
        {
            get
            {
                string[] candidates =
                {
                    // 部署版：BuildAndCopy.ps1 把 packages\netcoredbg.3.2.0 拷成 <IDE>\netcoredbg
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                        "netcoredbg", "bin", "netcoredbg", "netcoredbg.exe"),
                    // 开发期：真源
                    @"D:\FreePressProjects\packages\netcoredbg.3.2.0\bin\netcoredbg\netcoredbg.exe",
                    // 旧路径兜底：迁移前残留的副本
                    @"D:\FreePress\DLL\netcoredbg\bin\netcoredbg\netcoredbg.exe",
                };
                foreach (string c in candidates)
                {
                    if (File.Exists(c)) return c;
                }
                // 全都不存在时返回部署路径，让上层抛出带完整路径的 FileNotFoundException
                return candidates[0];
            }
        }

        private Process _proc;
        private Stream _sin;
        private bool _started;
        private int _seq;
        private readonly ConcurrentDictionary<int, List<string>> _pending = new();
        private readonly List<string> _events = new();
        private readonly object _eventsLock = new();
        private Thread _reader;
        private int _runningThreadId = -1;

        public event EventHandler<DebugStopEventArgs> Stopped;
        public event EventHandler Exited;
        public event EventHandler<string> ConsoleOutput;
        public event EventHandler<string> LogMessage;

        /// <summary>
        /// 捕获所有异常（netcoredbg 的 "all" 过滤器）还是只捕获未处理异常（"uncaught"）。
        /// 默认 true：任何异常都要停下来并把位置交给编辑器。
        /// </summary>
        public bool BreakOnAllExceptions { get; set; } = true;
        public event Action Started;

        public bool IsRunning => _proc != null && !_proc.HasExited;

        /// <summary>启动 netcoredbg 并完成 launch（阻塞等待配置完成）。</summary>
        public void Start(string programDll, string cwd, Dictionary<string, List<BreakpointArg>> breakpoints)
        {
            if (_started)
            {
                throw new InvalidOperationException("调试器已启动。");
            }
            if (!File.Exists(NetcoredbgPath))
            {
                throw new FileNotFoundException("未找到 netcoredbg: " + NetcoredbgPath);
            }
            if (!File.Exists(programDll))
            {
                throw new FileNotFoundException("未找到要调试的程序: " + programDll);
            }

            var psi = new ProcessStartInfo
            {
                FileName = NetcoredbgPath,
                Arguments = "--interpreter=vscode",
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            _proc = Process.Start(psi);
            _sin = _proc.StandardInput.BaseStream;
            _reader = new Thread(ReadLoop) { IsBackground = true };
            _reader.Start();
            Thread.Sleep(1500); // 等 netcoredbg 建好 CommandLoop

            Send("initialize", "{\"adapterID\":\"netcoredbg\",\"linesStartAt1\":true,\"columnsStartAt1\":true}");
            // 默认就捕获所有异常（all）：用户要的是"任何异常都停下来并把位置告诉编辑器"，
            // 而不是默认什么都不停、只能靠断点碰运气。
            Send("setExceptionBreakpoints", "{\"filters\":[" + (BreakOnAllExceptions ? "\"all\"" : "\"uncaught\"") + "]}");
            Send("launch",
                "{\"program\":\"" + Esc(programDll) + "\",\"cwd\":\"" + Esc(cwd) +
                "\",\"justMyCode\":false,\"requireExactSource\":false,\"stopOnEntry\":false}");
            // 设断点
            if (breakpoints != null)
            {
                foreach (var kv in breakpoints)
                {
                    SetBreakpoints(kv.Key, kv.Value);
                }
            }
            Send("configurationDone", "{}");
            _started = true;
            Started?.Invoke();
            LogMessage?.Invoke(this, "调试会话已启动: " + Path.GetFileName(programDll));
        }

        /// <summary>设置（或刷新）某文件的断点集合（支持条件/命中/日志）。</summary>
        public void SetBreakpoints(string file, List<BreakpointArg> bps)
        {
            if (_proc == null) return;   // 启动期 _started 尚未置位，但 _proc 已创建，须允许发送
            string items = bps != null && bps.Count > 0
                ? string.Join(",", bps.Select(b => BuildBpJson(b)))
                : "";
            Send("setBreakpoints",
                "{\"source\":{\"path\":\"" + Esc(file) + "\"},\"breakpoints\":[" + items + "]}");
        }

        public void SetBreakpoints(string file, List<int> lines)
        {
            SetBreakpoints(file, lines?.Select(l => new BreakpointArg { Line = l }).ToList());
        }

        private static string BuildBpJson(BreakpointArg b)
        {
            var sb = new StringBuilder("{\"line\":" + b.Line);
            if (!string.IsNullOrEmpty(b.Condition)) sb.Append(",\"condition\":\"" + Esc(b.Condition) + "\"");
            if (!string.IsNullOrEmpty(b.HitCount)) sb.Append(",\"hitCondition\":\"" + Esc(b.HitCount) + "\"");
            if (!string.IsNullOrEmpty(b.LogMessage)) sb.Append(",\"logMessage\":\"" + Esc(b.LogMessage) + "\"");
            sb.Append("}");
            return sb.ToString();
        }

        public void Continue() => Send("continue", "{\"threadId\":" + _runningThreadId + "}");

        /// <summary>暂停：使用已知的运行线程；若尚不知道线程 ID（如刚启动），用 1 兜底。</summary>
        public void Pause()
        {
            int tid = _runningThreadId > 0 ? _runningThreadId : 1;
            Send("pause", "{\"threadId\":" + tid + "}");
        }

        public void Next() => Send("next", "{\"threadId\":" + _runningThreadId + "}");
        public void StepIn() => Send("stepIn", "{\"threadId\":" + _runningThreadId + "}");
        public void StepOut() => Send("stepOut", "{\"threadId\":" + _runningThreadId + "}");

        /// <summary>动态切换异常断点（不需要重启调试会话）。</summary>
        public void SetExceptionBreakpoints(bool breakOnException)
        {
            if (_proc == null) return;
            // netcoredbg 支持 "all"（所有异常）和 "uncaught"（仅未捕获）
            string filters = breakOnException ? "[\"all\"]" : "[\"uncaught\"]";
            Send("setExceptionBreakpoints", "{\"filters\":" + filters + "}");
        }

        /// <summary>停止调试（disconnect + 关闭进程）。</summary>
        public void Stop()
        {
            if (!_started)
            {
                return;
            }
            try
            {
                SendNoWait("disconnect", "{}");
            }
            catch { }
            try { _proc?.Kill(); } catch { }
            _started = false;
        }

        /// <summary>取当前线程调用栈。</summary>
        public List<StackFrameInfo> GetStack()
        {
            if (_runningThreadId <= 0) return new List<StackFrameInfo>();
            string resp = Send("stackTrace", "{\"threadId\":" + _runningThreadId + "}");
            var list = new List<StackFrameInfo>();
            var arr = JsonGetArray(resp, "body.stackFrames");
            foreach (var f in arr)
            {
                var sf = new StackFrameInfo
                {
                    Id = int.Parse(GetMember(f, "id")),
                    Name = Unesc(GetMember(f, "name")),
                    File = Unesc(GetMember(f, "source.path") ?? ""),
                    Line = int.TryParse(GetMember(f, "line"), out var l) ? l : 0
                };
                list.Add(sf);
            }
            return list;
        }

        /// <summary>取指定帧的局部变量（scopes[0]）。</summary>
        public List<VariableInfo> GetVariables(int frameId)
        {
            string scopes = Send("scopes", "{\"frameId\":" + frameId + "}");
            string vref = GetMember(scopes, "scopes[0].variablesReference");
            if (string.IsNullOrEmpty(vref)) return new List<VariableInfo>();
            return GetVariablesByRef(int.Parse(vref));
        }

        /// <summary>按 variablesReference 取变量（用于展开嵌套对象）。</summary>
        public List<VariableInfo> GetVariablesByRef(int variablesReference)
        {
            string vars = Send("variables", "{\"variablesReference\":" + variablesReference + "}");
            var list = new List<VariableInfo>();
            var arr = JsonGetArray(vars, "body.variables");
            foreach (var v in arr)
            {
                list.Add(new VariableInfo
                {
                    Name = Unesc(GetMember(v, "name")),
                    Value = Unesc(GetMember(v, "value")),
                    Type = Unesc(GetMember(v, "type")),
                    VariablesReference = int.TryParse(GetMember(v, "variablesReference"), out var vr) ? vr : 0
                });
            }
            return list;
        }

        /// <summary>在指定帧求值表达式。</summary>
        public string Evaluate(string expression, int frameId)
        {
            string resp = Send("evaluate",
                "{\"expression\":\"" + Esc(expression) + "\",\"frameId\":" + frameId + "}");
            string ok = GetMember(resp, "success");
            return string.Equals(ok, "true", StringComparison.OrdinalIgnoreCase)
                ? Unesc(GetMember(resp, "body.result"))
                : "求值失败: " + Unesc(GetMember(resp, "message"));
        }

        public void Dispose()
        {
            Stop();
            try { _proc?.Dispose(); } catch { }
        }

        // ------------------------------------------------------------------
        // 内部：帧读写
        // ------------------------------------------------------------------

        private static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        private static string Unesc(string s) => s == null ? null : s.Replace("\\\"", "\"").Replace("\\\\", "\\");

        private void ReadLoop()
        {
            try
            {
                var s = _proc.StandardOutput.BaseStream;
                while (true)
                {
                    string line = ReadLine(s);
                    if (line == null) break;
                    if (!line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) continue;
                    int len = int.Parse(line.Substring(line.IndexOf(':') + 1).Trim());
                    ReadLine(s);
                    byte[] buf = new byte[len];
                    ReadExact(s, buf, len);
                    string msg = Encoding.UTF8.GetString(buf);
                    if (msg.Contains("\"type\":\"response\""))
                    {
                        int rs = GetInt(msg, "request_seq");
                        if (rs > 0 && _pending.TryGetValue(rs, out var list)) list.Add(msg);
                    }
                    else if (msg.Contains("\"type\":\"event\""))
                    {
                        DispatchEvent(msg);
                    }
                }
            }
            catch { }
        }

        private void DispatchEvent(string msg)
        {
            string ev = GetMember(msg, "event");
            if (ev == "stopped")
            {
                DebugStopEventArgs args = ParseStoppedEvent(msg);
                _runningThreadId = args.ThreadId;
                // 日志断点：reason == "breakpoint" 且 body.allThreadsStopped == true 时不中断
                // netcoredbg 对 logMessage breakpoint 不发 stopped 事件，而是直接 output 日志。
                // 注意：不要在 reader 线程内同步调用 GetStack()（其内部 Send 等待本线程读取 response，会死锁）。
                // file/line 由 MainWindow 在 UI 线程异步取栈定位。
                Stopped?.Invoke(this, args);
            }
            else if (ev == "exited" || ev == "terminated")
            {
                Exited?.Invoke(this, EventArgs.Empty);
            }
            else if (ev == "output")
            {
                string output = Unesc(GetMember(msg, "body.output"));
                if (!string.IsNullOrEmpty(output))
                {
                    ConsoleOutput?.Invoke(this, output);
                }
            }
            else if (ev == "thread")
            {
                // 记录最新的线程 ID，Pause 按钮在 _runningThreadId 未知时有兜底
                string threadReason = GetMember(msg, "body.reason");
                int tid = int.TryParse(GetMember(msg, "body.threadId"), out var t) ? t : -1;
                if (tid > 0 && threadReason == "started")
                {
                    _runningThreadId = tid;
                }
            }
            else if (ev == "continued")
            {
                // 程序继续运行，清除当前线程标记
            }
        }

        /// <summary>
        /// 解析 DAP 的 stopped 事件。抽成静态方法是为了能被自测直接验证：
        /// 异常中断必须带上"异常类型 + 消息"，否则界面只能显示一个没头没尾的 "exception"。
        /// </summary>
        public static DebugStopEventArgs ParseStoppedEvent(string msg)
        {
            string reason = GetMember(msg, "body.reason");
            int tid = int.TryParse(GetMember(msg, "body.threadId"), out var t) ? t : -1;
            var args = new DebugStopEventArgs { Reason = reason, ThreadId = tid };
            if (string.Equals(reason, "exception", StringComparison.OrdinalIgnoreCase))
            {
                // DAP：body.text 是异常描述（如 "System.NullReferenceException: 未将对象引用设置到对象的实例"），
                // 有的实现放在 body.description。两个都取，缺一个也不至于只剩 "exception"。
                string text = Unesc(GetMember(msg, "body.text"));
                string desc = Unesc(GetMember(msg, "body.description"));
                args.ExceptionText = !string.IsNullOrEmpty(text) ? text
                    : (!string.IsNullOrEmpty(desc) ? desc : "异常（调试器没有给出描述）");
            }
            return args;
        }

        /// <summary>
        /// 补全异常信息：netcoredbg 的 stopped.text 只有 "Exception thrown: 'X' in Y.dll"，
        /// 真正的 message、类型名、完整栈和内部异常要从 DAP 的 exceptionInfo 取。
        /// 调用方必须在后台线程调用（Send 会等待 response，不能在 reader 线程里同步调）。
        /// </summary>
        public void EnrichException(DebugStopEventArgs args)
        {
            if (args == null || !args.IsException || args.ThreadId <= 0 || _proc == null) return;
            try
            {
                string resp = Send("exceptionInfo", "{\"threadId\":" + args.ThreadId + "}");
                ApplyExceptionInfo(args, resp);
            }
            catch
            {
                // netcoredbg 版本不支持 exceptionInfo 时保持 stopped 里的原文，不能影响断点流程。
            }
        }

        /// <summary>把 DAP exceptionInfo 响应合并进停止事件；抽成静态方法便于自测。</summary>
        public static void ApplyExceptionInfo(DebugStopEventArgs args, string responseJson)
        {
            if (args == null || string.IsNullOrEmpty(responseJson)) return;
            using (JsonDocument doc = JsonDocument.Parse(responseJson))
            {
                JsonElement root = doc.RootElement;
                JsonElement body;
                if (!root.TryGetProperty("body", out body)) return;
                JsonElement details;
                bool hasDetails = body.TryGetProperty("details", out details);

                string typeName = hasDetails ? GetJsonString(details, "typeName") : string.Empty;
                string message = hasDetails ? GetJsonString(details, "message") : string.Empty;
                string stackTrace = hasDetails ? GetJsonString(details, "stackTrace") : string.Empty;
                string description = GetJsonString(body, "description");

                if (!string.IsNullOrEmpty(message))
                {
                    args.ExceptionText = string.IsNullOrEmpty(typeName)
                        ? message
                        : typeName + ": " + message;
                }
                else if (!string.IsNullOrEmpty(description))
                {
                    args.ExceptionText = description;
                }

                if (hasDetails && details.TryGetProperty("innerException", out JsonElement inner)
                    && inner.ValueKind == JsonValueKind.Array)
                {
                    var sb = new StringBuilder();
                    foreach (JsonElement item in inner.EnumerateArray())
                    {
                        AppendInnerException(sb, item, "  ");
                    }
                    args.ExceptionInner = sb.ToString().TrimEnd();
                }
                args.ExceptionStack = stackTrace;
            }
        }

        private static string GetJsonString(JsonElement element, string name)
        {
            JsonElement value;
            return element.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;
        }

        private static void AppendInnerException(StringBuilder sb, JsonElement item, string indent)
        {
            string type = GetJsonString(item, "typeName");
            string message = GetJsonString(item, "message");
            sb.Append(indent).Append(string.IsNullOrEmpty(type) ? "InnerException" : type);
            if (!string.IsNullOrEmpty(message)) sb.Append(": ").Append(message);
            sb.AppendLine();
            JsonElement inner;
            if (item.TryGetProperty("innerException", out inner) && inner.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement child in inner.EnumerateArray())
                {
                    AppendInnerException(sb, child, indent + "  ");
                }
            }
        }

        private void SendNoWait(string command, string argsJson)
        {
            if (_sin == null) return;
            WriteFrame(command, argsJson);
        }

        private string Send(string command, string argsJson)
        {
            int seq = WriteFrame(command, argsJson);
            var list = new List<string>();
            _pending[seq] = list;
            DateTime end = DateTime.UtcNow.AddSeconds(25);
            while (DateTime.UtcNow < end)
            {
                if (list.Count > 0) return list[0];
                Thread.Sleep(15);
            }
            throw new TimeoutException("请求超时: " + command);
        }

        private int WriteFrame(string command, string argsJson)
        {
            int seq = ++_seq;
            string json = "{\"seq\":" + seq + ",\"type\":\"request\",\"command\":\"" + command + "\",\"arguments\":" + argsJson + "}";
            byte[] body = Encoding.UTF8.GetBytes(json);
            byte[] head = Encoding.ASCII.GetBytes("Content-Length: " + body.Length + "\r\n\r\n");
            lock (_sin)
            {
                _sin.Write(head, 0, head.Length);
                _sin.Write(body, 0, body.Length);
                _sin.Flush();
            }
            return seq;
        }

        private static string ReadLine(Stream s)
        {
            var sb = new StringBuilder();
            int prev = -1;
            while (true)
            {
                int b = s.ReadByte();
                if (b < 0) return sb.Length == 0 ? null : sb.ToString();
                if (b == '\n' && prev == '\r') return sb.ToString();
                if (b != '\r') sb.Append((char)b);
                prev = b;
            }
        }

        private static void ReadExact(Stream s, byte[] buf, int count)
        {
            int read = 0;
            while (read < count)
            {
                int n = s.Read(buf, read, count - read);
                if (n <= 0) throw new EndOfStreamException();
                read += n;
            }
        }

        private static int GetInt(string json, string field)
        {
            string v = GetMember(json, field);
            int.TryParse(v, out int r);
            return r;
        }

        // ------------------------------------------------------------------
        // 极简 JSON 提取（DAP 结构已知，无需完整解析器）
        // ------------------------------------------------------------------

        private static string GetMember(string json, string path)
        {
            // 支持 scopes[0].variablesReference / source.path / body.threadId 等
            var parts = path.Split('.');
            string cur = json;
            foreach (string raw in parts)
            {
                if (cur == null) return null;
                string p = raw;
                int idx = -1, bi = p.IndexOf('[');
                if (bi >= 0)
                {
                    int close = p.IndexOf(']');
                    if (int.TryParse(p.Substring(bi + 1, close - bi - 1), out int parsed)) idx = parsed;
                    p = p.Substring(0, bi);
                }
                cur = FindMember(cur, p, idx);
            }
            return cur;
        }

        private static List<string> JsonGetArray(string json, string path)
        {
            string arr = GetMember(json, path);
            return SplitArray(arr);
        }

        private static List<string> SplitArray(string arrJson)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(arrJson) || !arrJson.StartsWith("[")) return list;
            int depth = 0, pos = 1;
            for (int i = 1; i < arrJson.Length; i++)
            {
                char c = arrJson[i];
                if (c == '[' || c == '{') depth++;
                else if (c == ']' || c == '}') { depth--; if (depth == 0 && i == arrJson.Length - 1) break; }
                else if (c == ',' && depth == 0)
                {
                    list.Add(arrJson.Substring(pos, i - pos).Trim());
                    pos = i + 1;
                }
            }
            if (pos < arrJson.Length) list.Add(arrJson.Substring(pos).TrimEnd(']'));
            return list;
        }

        private static string FindMember(string json, string name, int arrayIndex)
        {
            int i = json.IndexOf("\"" + name + "\":", StringComparison.Ordinal);
            if (i < 0) return null;
            i += name.Length + 3;
            while (i < json.Length && (json[i] == ' ' || json[i] == '\r' || json[i] == '\n')) i++;
            if (i >= json.Length) return null;
            char c = json[i];
            if (c == '{')
            {
                int d = 0;
                for (int k = i; k < json.Length; k++)
                {
                    if (json[k] == '{') d++;
                    else if (json[k] == '}') { d--; if (d == 0) return json.Substring(i, k - i + 1); }
                }
                return null;
            }
            if (c == '[')
            {
                int d = 0;
                for (int k = i; k < json.Length; k++)
                {
                    if (json[k] == '[') d++;
                    else if (json[k] == ']') { d--; if (d == 0) return json.Substring(i, k - i + 1); }
                }
                return null;
            }
            if (c == '"')
            {
                int k = i + 1;
                while (k < json.Length && json[k] != '"') { if (json[k] == '\\') k++; k++; }
                return json.Substring(i + 1, k - i - 1);
            }
            int e = i;
            while (e < json.Length && "0123456789.-truefalsn".IndexOf(json[e]) >= 0) e++;
            return json.Substring(i, e - i);
        }
    }
}
