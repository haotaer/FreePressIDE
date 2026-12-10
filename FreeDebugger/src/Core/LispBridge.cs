using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace FreePress.Debugger.Core
{
    /// <summary>CAD 宿主心跳信息：用来判断“编辑器是否真的连接到了 CAD”。</summary>
    public sealed class LispBridgeHeartbeat
    {
        public bool Found { get; set; }
        public int ProcessId { get; set; }
        public DateTime TimestampUtc { get; set; }
        public string Version { get; set; }

        /// <summary>产品自述（"AutoCAD 24.3" 等），IDE 用来在多实例里区分。</summary>
        public string Product { get; set; }

        public LispBridgeHeartbeat()
        {
            Version = string.Empty;
            Product = string.Empty;
        }

        public bool IsFresh
        {
            get
            {
                if (!Found)
                {
                    return false;
                }
                double age = (DateTime.UtcNow - TimestampUtc).TotalSeconds;
                return age >= -5 && age <= LispBridge.HeartbeatStaleSeconds;
            }
        }
    }

    /// <summary>
    /// 编辑器与 CAD 之间的文件桥。
    ///
    /// 为什么不用 acedInvoke：acedInvoke 只在“由 AutoLISP 调用进来”的上下文里可用，
    /// 从 .NET 命令里调用时连 (princ) 都会返回 RTERROR(-5001)。文件桥不依赖它：
    ///   编辑器写 req_&lt;id&gt;.txt → CAD 在空闲时执行 LISP 脚本 → 写 resp_&lt;id&gt;.txt
    /// 两侧都只是普通文件读写，因此 CAD 内窗口和独立编辑器可以共用同一套逻辑。
    /// </summary>
    public static class LispBridge
    {
        /// <summary>
        /// 桥协议版本。CAD 侧插件与 IDE 各带一份，心跳里回传这一位。
        /// 2：脚本文件名带源文件名（script_&lt;id&gt;__&lt;文件名&gt;.lsp），命令行可读。
        /// 版本对不上说明 AutoCAD 里还是旧插件（.NET 程序集换不掉，必须重启 CAD 再 NETLOAD），
        /// IDE 会据此在状态栏提示，否则用户会以为"改了没用"。
        /// </summary>
        public const string ProtocolVersion = "3";

        /// <summary>心跳超过这个秒数就认为 CAD 未连接。</summary>
        public const int HeartbeatStaleSeconds = 8;

        /// <summary>超过这个秒数的请求/响应文件会被清理。</summary>
        private const int FileRetentionMinutes = 30;

        /// <summary>
        /// 本进程的桥目录分流号。插件启动时置为自己的进程号，于是每个 CAD 进程
        /// 各用一套请求/响应目录，多开时不会互相抢请求。0 仅用于旧的共享目录。
        /// </summary>
        public static int HostProcessId;

        public static string HostsRoot
        {
            get { return Path.Combine(Path.GetTempPath(), "FreeLispDebugger", "hosts"); }
        }

        public static string HostRoot(int processId)
        {
            return Path.Combine(HostsRoot, "p" + processId.ToString(CultureInfo.InvariantCulture));
        }

        public static string LegacyRoot
        {
            get { return Path.Combine(Path.GetTempPath(), "FreeLispDebugger", "bridge"); }
        }

        public static string RootDirectory
        {
            get
            {
                int pid = HostProcessId;
                return pid > 0 ? HostRoot(pid) : LegacyRoot;
            }
        }

        public static string HeartbeatPath
        {
            get { return Path.Combine(RootDirectory, "cad_host.heartbeat"); }
        }

        public static string RequestPath(string id)
        {
            return Path.Combine(RootDirectory, "req_" + id + ".txt");
        }

        public static string ResponsePath(string id)
        {
            return Path.Combine(RootDirectory, "resp_" + id + ".txt");
        }

        public static string ResultPath(string id)
        {
            return Path.Combine(RootDirectory, "res_" + id + ".txt");
        }

        public static string ScriptPath(string id)
        {
            return Path.Combine(RootDirectory, "script_" + id + ".lsp");
        }

        public static string RuntimeErrorPath(string id)
        {
            return Path.Combine(RootDirectory, "err_" + id + ".txt");
        }

        /// <summary>CAD 侧捕获到的一条运行期错误，用于转发给独立运行的编辑器。</summary>
        public sealed class RuntimeErrorRecord
        {
            public string Source { get; set; }
            public string Message { get; set; }
            public string FilePath { get; set; }
            public int Line { get; set; }

            /// <summary>出错时正在执行的命令名（CMDNAMES），可为空。</summary>
            public string Command { get; set; }

            public DateTime TimestampUtc { get; set; }

            public RuntimeErrorRecord()
            {
                Source = string.Empty;
                Message = string.Empty;
                FilePath = string.Empty;
                Command = string.Empty;
            }
        }

        /// <summary>CAD 侧把运行期错误写成 err_&lt;id&gt;.txt，独立编辑器轮询取走。</summary>
        public static void WriteRuntimeError(string source, string message, string filePath, int line)
        {
            WriteRuntimeError(source, message, filePath, line, string.Empty);
        }

        /// <summary>CAD 侧把运行期错误写成 err_&lt;id&gt;.txt，独立编辑器轮询取走。</summary>
        public static void WriteRuntimeError(string source, string message, string filePath, int line, string command)
        {
            WriteRuntimeError(source, message, filePath, line, command, string.Empty);
        }

        /// <summary>带函数调用栈的错误记录（调试运行时由 __freelsp_frame 维护）。</summary>
        public static void WriteRuntimeError(
            string source, string message, string filePath, int line, string command, string stack)
        {
            WriteRuntimeError(source, message, filePath, line, command, stack, string.Empty);
        }

        /// <summary>
        /// 额外带一组 "key=value" 行（错误分类、现场变量、图纸名、平台等）。
        /// 编辑器按 key 取值，不认识的键会被忽略，所以老版本 IDE 读新文件也不会出错。
        /// </summary>
        public static void WriteRuntimeError(
            string source, string message, string filePath, int line, string command, string stack,
            string extraFields)
        {
            EnsureRoot();
            string id = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture)
                + "_" + Guid.NewGuid().ToString("N").Substring(0, 6);
            StringBuilder text = new StringBuilder();
            text.AppendLine("time=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            text.AppendLine("source=" + Escape(source ?? string.Empty));
            text.AppendLine("file=" + Escape(filePath ?? string.Empty));
            text.AppendLine("line=" + line.ToString(CultureInfo.InvariantCulture));
            text.AppendLine("command=" + Escape(command ?? string.Empty));
            text.AppendLine("message=" + Escape(message ?? string.Empty));
            if (!string.IsNullOrEmpty(stack))
            {
                text.AppendLine("stack=" + Escape(stack));
            }
            if (!string.IsNullOrEmpty(extraFields))
            {
                // 附加字段由调用方拼好，值里可能有换行，统一按行写入。
                text.Append(extraFields.EndsWith("\n", StringComparison.Ordinal)
                    ? extraFields
                    : extraFields + "\n");
            }
            File.WriteAllText(RuntimeErrorPath(id), text.ToString(), new UTF8Encoding(false));
        }

        /// <summary>
        /// 调试事件（断点命中、变量快照）。独立编辑器轮询取走后显示在“调试”面板，
        /// 这样即使暂停窗口出现在 CAD 进程里，编辑器也能留下完整的运行记录。
        /// </summary>
        public static string DebugEventPath(string id)
        {
            return Path.Combine(RootDirectory, "dbg_" + id + ".txt");
        }

        /// <summary>CAD 侧写一条调试记录，独立编辑器轮询取走。</summary>
        public static void WriteDebugEvent(string text)
        {
            try
            {
                EnsureRoot();
                string id = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture)
                    + "_" + Guid.NewGuid().ToString("N").Substring(0, 6);
                File.WriteAllText(DebugEventPath(id), text ?? string.Empty, new UTF8Encoding(false));
            }
            catch (Exception)
            {
                // 记录调试事件失败不能影响被调试的代码。
            }
        }

        /// <summary>读取并删除待取走的调试记录（按时间顺序）。</summary>
        public static List<string> ReadDebugEvents()
        {
            List<string> events = new List<string>();
            string[] files;
            try
            {
                if (!Directory.Exists(RootDirectory))
                {
                    return events;
                }
                files = Directory.GetFiles(RootDirectory, "dbg_*.txt");
            }
            catch (Exception)
            {
                return events;
            }

            Array.Sort(files, StringComparer.Ordinal);
            for (int i = 0; i < files.Length; i++)
            {
                try
                {
                    events.Add(File.ReadAllText(files[i], Encoding.UTF8));
                }
                catch (Exception)
                {
                    // 文件可能正被写入，下个轮询周期再读。
                    continue;
                }

                try
                {
                    File.Delete(files[i]);
                }
                catch (Exception)
                {
                    // 删除失败不影响显示。
                }
            }
            return events;
        }

        /// <summary>读取并删除待取走的运行期错误（按时间顺序）。</summary>
        public static List<RuntimeErrorRecord> ReadRuntimeErrors()
        {
            List<RuntimeErrorRecord> records = new List<RuntimeErrorRecord>();
            string[] files;
            try
            {
                if (!Directory.Exists(RootDirectory))
                {
                    return records;
                }
                files = Directory.GetFiles(RootDirectory, "err_*.txt");
            }
            catch (Exception)
            {
                return records;
            }

            Array.Sort(files, StringComparer.Ordinal);
            for (int i = 0; i < files.Length; i++)
            {
                RuntimeErrorRecord record;
                try
                {
                    record = ParseRuntimeError(File.ReadAllText(files[i], Encoding.UTF8));
                }
                catch (Exception)
                {
                    // 文件可能正被写入，下个轮询周期再读。
                    continue;
                }

                records.Add(record);
                try
                {
                    File.Delete(files[i]);
                }
                catch (Exception)
                {
                    // 删除失败不影响显示。
                }
            }
            return records;
        }

        private static RuntimeErrorRecord ParseRuntimeError(string text)
        {
            RuntimeErrorRecord record = new RuntimeErrorRecord();
            string[] lines = (text ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                string key = lines[i].Substring(0, eq);
                string value = Unescape(lines[i].Substring(eq + 1));
                if (key == "source")
                {
                    record.Source = value;
                }
                else if (key == "message")
                {
                    record.Message = value;
                }
                else if (key == "file")
                {
                    record.FilePath = value;
                }
                else if (key == "line")
                {
                    int line;
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out line))
                    {
                        record.Line = line;
                    }
                }
                else if (key == "command")
                {
                    record.Command = value;
                }
                else if (key == "time")
                {
                    DateTime time;
                    if (DateTime.TryParse(value, CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out time))
                    {
                        record.TimestampUtc = time.ToUniversalTime();
                    }
                }
            }
            return record;
        }

        public static void EnsureRoot()
        {
            Directory.CreateDirectory(RootDirectory);
        }

        public static string NewRequestId()
        {
            return DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture)
                + "_" + Guid.NewGuid().ToString("N").Substring(0, 8);
        }

        // ------------------------------------------------------------------
        // 编辑器侧：发请求、收响应
        // ------------------------------------------------------------------

        /// <summary>写入一个请求并返回请求 id。写失败时返回 null。</summary>
        public static string SubmitRequest(string kind, string payload)
        {
            try
            {
                EnsureRoot();
                CleanupOldFiles();

                string id = NewRequestId();
                StringBuilder sb = new StringBuilder();
                sb.Append("id=").Append(id).Append('\n');
                sb.Append("kind=").Append(kind ?? "ping").Append('\n');
                sb.Append("pid=").Append(Process.GetCurrentProcess().Id).Append('\n');
                sb.Append("protocol=").Append(ProtocolVersion).Append('\n');
                sb.Append("--payload--\n");
                sb.Append(payload ?? string.Empty);

                // 先写临时文件再改名，避免 CAD 读到半个请求。
                string path = RequestPath(id);
                string temp = path + ".tmp";
                File.WriteAllText(temp, sb.ToString(), new UTF8Encoding(false));
                File.Move(temp, path);
                return id;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>尝试读取响应。响应未就绪时返回 false。</summary>
        public static bool TryReadResponse(string id, out bool ok, out string payload)
        {
            ok = false;
            payload = string.Empty;
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            string path = ResponsePath(id);
            string text;
            try
            {
                if (!File.Exists(path))
                {
                    return false;
                }
                text = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception)
            {
                return false;
            }

            return ParseResponse(text, out ok, out payload);
        }

        internal static bool ParseResponse(string text, out bool ok, out string payload)
        {
            ok = false;
            payload = string.Empty;
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            int split = text.IndexOf('\n');
            string head = (split < 0 ? text : text.Substring(0, split)).Trim();
            if (head.Length == 0)
            {
                return false;
            }

            ok = string.Equals(head, "OK", StringComparison.OrdinalIgnoreCase);
            payload = split < 0 ? string.Empty : text.Substring(split + 1);
            return true;
        }

        public static void WriteResponse(string id, bool ok, string payload)
        {
            try
            {
                EnsureRoot();
                string path = ResponsePath(id);
                string temp = path + ".tmp";
                File.WriteAllText(temp,
                    (ok ? "OK" : "ERR") + "\n" + (payload ?? string.Empty),
                    new UTF8Encoding(false));
                File.Move(temp, path);
            }
            catch (Exception)
            {
                // 写响应失败时编辑器会按超时处理。
            }
        }

        /// <summary>读取 LISP 脚本写出的结果（第一行 OK|… 或 ERR|…）。</summary>
        public static bool TryReadScriptResult(string id, out string line)
        {
            line = string.Empty;
            string path = ResultPath(id);
            try
            {
                if (!File.Exists(path))
                {
                    return false;
                }

                // LISP 的 open 写文件用的是当前代码页，先按 UTF-8 读，失败再按系统默认编码。
                string text;
                try
                {
                    text = File.ReadAllText(path, new UTF8Encoding(false));
                }
                catch (Exception)
                {
                    text = File.ReadAllText(path, Encoding.Default);
                }

                string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].Length > 0)
                    {
                        line = lines[i];
                        return true;
                    }
                }
            }
            catch (Exception)
            {
                return false;
            }
            return false;
        }

        // ------------------------------------------------------------------
        // CAD 侧：心跳、取请求
        // ------------------------------------------------------------------

        public static void WriteHeartbeat()
        {
            WriteHeartbeat(null);
        }

        /// <summary>写心跳：pid|时间|协议|产品名（产品名可选，旧格式仍可读）。</summary>
        public static void WriteHeartbeat(string product)
        {
            try
            {
                EnsureRoot();
                string text = Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture)
                    + "|" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture)
                    + "|" + ProtocolVersion
                    + "|" + (product ?? string.Empty).Replace("|", "/");
                File.WriteAllText(HeartbeatPath, text, new UTF8Encoding(false));
            }
            catch (Exception)
            {
                // 心跳写失败只影响连接状态显示。
            }
        }

        public static LispBridgeHeartbeat ReadHeartbeat()
        {
            return ReadHeartbeat(null);
        }

        public static LispBridgeHeartbeat ReadHeartbeat(string rootDirectory)
        {
            LispBridgeHeartbeat beat = new LispBridgeHeartbeat();
            try
            {
                string directory = string.IsNullOrEmpty(rootDirectory) ? RootDirectory : rootDirectory;
                string path = Path.Combine(directory, "cad_host.heartbeat");
                if (!File.Exists(path))
                {
                    return beat;
                }

                string[] parts = File.ReadAllText(path, Encoding.UTF8).Split('|');
                if (parts.Length < 2)
                {
                    return beat;
                }

                int pid;
                long ticks;
                if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out pid))
                {
                    return beat;
                }
                if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks))
                {
                    return beat;
                }

                beat.Found = true;
                beat.ProcessId = pid;
                beat.TimestampUtc = new DateTime(ticks, DateTimeKind.Utc);
                beat.Version = parts.Length > 2 ? parts[2] : string.Empty;
                beat.Product = parts.Length > 3 ? parts[3] : string.Empty;
            }
            catch (Exception)
            {
                // 心跳文件损坏按未连接处理。
            }
            return beat;
        }

        /// <summary>CAD 是否已连接（心跳新鲜）。独立编辑器据此判断“能不能连上 CAD”。</summary>
        public static bool IsCadConnected()
        {
            return ReadHeartbeat().IsFresh;
        }

        /// <summary>按时间顺序取出最早的一个请求。</summary>
        public static bool TryDequeueRequest(out string id, out string kind, out string payload)
        {
            id = null;
            kind = string.Empty;
            payload = string.Empty;

            string[] files;
            try
            {
                if (!Directory.Exists(RootDirectory))
                {
                    return false;
                }
                files = Directory.GetFiles(RootDirectory, "req_*.txt");
            }
            catch (Exception)
            {
                return false;
            }

            if (files.Length == 0)
            {
                return false;
            }

            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            string path = files[0];
            string text;
            try
            {
                text = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception)
            {
                // 可能正在写入，下一次空闲再试。
                return false;
            }

            string fileName = Path.GetFileNameWithoutExtension(path);
            id = fileName.Substring(4);

            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int bodyStart = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i] == "--payload--")
                {
                    bodyStart = i + 1;
                    break;
                }
                int eq = lines[i].IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }
                string key = lines[i].Substring(0, eq);
                string value = lines[i].Substring(eq + 1);
                if (string.Equals(key, "kind", StringComparison.OrdinalIgnoreCase))
                {
                    kind = value.Trim();
                }
            }

            if (bodyStart >= 0 && bodyStart < lines.Length)
            {
                StringBuilder sb = new StringBuilder();
                for (int i = bodyStart; i < lines.Length; i++)
                {
                    if (i > bodyStart)
                    {
                        sb.Append('\n');
                    }
                    sb.Append(lines[i]);
                }
                payload = sb.ToString();
            }

            return true;
        }

        public static void DeleteRequest(string id)
        {
            try
            {
                string path = RequestPath(id);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
                // 删除失败时下次会被当成重复请求，忽略即可。
            }
        }

        public static void DeleteFiles(string id)
        {
            DeleteRequest(id);
            try
            {
                string[] paths = new string[]
                {
                    ResponsePath(id), ResultPath(id), ScriptPath(id)
                };
                for (int i = 0; i < paths.Length; i++)
                {
                    if (File.Exists(paths[i]))
                    {
                        File.Delete(paths[i]);
                    }
                }
            }
            catch (Exception)
            {
                // 清理失败不影响功能。
            }
        }

        /// <summary>清理陈旧文件，避免临时目录无限增长。</summary>
        public static void CleanupOldFiles()
        {
            try
            {
                if (!Directory.Exists(RootDirectory))
                {
                    return;
                }

                DateTime limit = DateTime.UtcNow.AddMinutes(-FileRetentionMinutes);
                string[] files = Directory.GetFiles(RootDirectory);
                for (int i = 0; i < files.Length; i++)
                {
                    try
                    {
                        FileInfo info = new FileInfo(files[i]);
                        if (info.LastWriteTimeUtc < limit)
                        {
                            info.Delete();
                        }
                    }
                    catch (Exception)
                    {
                        // 单个文件删除失败忽略。
                    }
                }
            }
            catch (Exception)
            {
                // 清理失败不影响功能。
            }
        }

        // ------------------------------------------------------------------
        // 负载：加载请求 / 加载结果 / 编译结果
        // ------------------------------------------------------------------

        private const string BodyMarker = "--body--";

        public static string EncodeLoadRequest(LoadRequest request, Encoding encoding, bool hasBom)
        {
            string body = request.InstrumentedText != null && request.InstrumentedText.Length > 0
                ? request.InstrumentedText
                : (request.BodyText ?? string.Empty);
            bool hasBody = body.Length > 0;
            bool formByForm = request.Mode == LoadMode.FormByForm
                || (request.InstrumentedText != null && request.InstrumentedText.Length > 0);

            StringBuilder sb = new StringBuilder();
            sb.Append("path=").Append(Escape(request.FilePath)).Append('\n');
            sb.Append("mode=").Append(formByForm ? "forms" : "standard").Append('\n');
            sb.Append("allow=").Append(request.AllowSyntaxErrors ? "1" : "0").Append('\n');
            sb.Append("temporary=").Append(hasBody ? "1" : "0").Append('\n');
            sb.Append("encoding=").Append(Escape(encoding != null ? encoding.WebName : "utf-8")).Append('\n');
            sb.Append("bom=").Append(hasBom ? "1" : "0").Append('\n');
            if (hasBody)
            {
                sb.Append(BodyMarker).Append('\n');
                sb.Append(body);
            }
            return sb.ToString();
        }

        public sealed class LoadRequestPayload
        {
            public string FilePath = string.Empty;
            public bool FormByForm;
            public bool AllowSyntaxErrors;
            public bool HasBody;
            public string EncodingName = "utf-8";
            public bool HasBom;
            public string Body = string.Empty;
        }

        public static LoadRequestPayload DecodeLoadRequest(string payload)
        {
            LoadRequestPayload result = new LoadRequestPayload();
            if (payload == null)
            {
                return result;
            }

            string[] lines = payload.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int bodyStart = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i] == BodyMarker)
                {
                    bodyStart = i + 1;
                    break;
                }

                int eq = lines[i].IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                string key = lines[i].Substring(0, eq).Trim();
                string value = Unescape(lines[i].Substring(eq + 1));
                if (string.Equals(key, "path", StringComparison.OrdinalIgnoreCase))
                {
                    result.FilePath = value;
                }
                else if (string.Equals(key, "mode", StringComparison.OrdinalIgnoreCase))
                {
                    result.FormByForm = string.Equals(value, "forms", StringComparison.OrdinalIgnoreCase);
                }
                else if (string.Equals(key, "allow", StringComparison.OrdinalIgnoreCase))
                {
                    result.AllowSyntaxErrors = value == "1";
                }
                else if (string.Equals(key, "temporary", StringComparison.OrdinalIgnoreCase))
                {
                    result.HasBody = value == "1" || result.HasBody;
                }
                else if (string.Equals(key, "encoding", StringComparison.OrdinalIgnoreCase))
                {
                    result.EncodingName = string.IsNullOrEmpty(value) ? "utf-8" : value;
                }
                else if (string.Equals(key, "bom", StringComparison.OrdinalIgnoreCase))
                {
                    result.HasBom = value == "1";
                }
            }

            if (bodyStart >= 0)
            {
                StringBuilder sb = new StringBuilder();
                for (int i = bodyStart; i < lines.Length; i++)
                {
                    if (i > bodyStart)
                    {
                        sb.Append('\n');
                    }
                    sb.Append(lines[i]);
                }
                result.Body = sb.ToString();
                result.HasBody = result.Body.Length > 0;
            }

            return result;
        }

        public static string EncodeLoadOutcome(LoadOutcome outcome)
        {
            if (outcome == null)
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("success=").Append(outcome.Success ? "1" : "0").Append('\n');
            sb.Append("stopped=").Append(outcome.Stopped ? "1" : "0").Append('\n');
            sb.Append("mode=").Append(outcome.Mode == LoadMode.FormByForm ? "1" : "0").Append('\n');
            sb.Append("path=").Append(Escape(outcome.FilePath)).Append('\n');
            sb.Append("raw=").Append(Escape(outcome.RawMessage)).Append('\n');
            sb.Append("friendly=").Append(Escape(outcome.FriendlyMessage)).Append('\n');
            sb.Append("suggestion=").Append(Escape(outcome.Suggestion)).Append('\n');
            sb.Append("forms=").Append(outcome.FormsLoaded.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("total=").Append(outcome.TotalForms.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("line=").Append(outcome.Line.HasValue ? outcome.Line.Value.ToString(CultureInfo.InvariantCulture) : string.Empty).Append('\n');
            sb.Append("column=").Append(outcome.Column.HasValue ? outcome.Column.Value.ToString(CultureInfo.InvariantCulture) : string.Empty).Append('\n');
            sb.Append("elapsed=").Append(outcome.ElapsedMs.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("last=").Append(Escape(outcome.LastValue)).Append('\n');
            for (int i = 0; i < outcome.Notes.Count; i++)
            {
                sb.Append("note=").Append(Escape(outcome.Notes[i])).Append('\n');
            }
            return sb.ToString();
        }

        public static LoadOutcome DecodeLoadOutcome(string payload)
        {
            LoadOutcome outcome = new LoadOutcome();
            if (string.IsNullOrEmpty(payload))
            {
                return outcome;
            }

            string[] lines = payload.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                string key = lines[i].Substring(0, eq).Trim();
                string value = Unescape(lines[i].Substring(eq + 1));
                switch (key.ToLowerInvariant())
                {
                    case "success":
                        outcome.Success = value == "1";
                        break;
                    case "stopped":
                        outcome.Stopped = value == "1";
                        break;
                    case "mode":
                        outcome.Mode = value == "1" ? LoadMode.FormByForm : LoadMode.Standard;
                        break;
                    case "path":
                        outcome.FilePath = value;
                        break;
                    case "raw":
                        outcome.RawMessage = value;
                        break;
                    case "friendly":
                        outcome.FriendlyMessage = value;
                        break;
                    case "suggestion":
                        outcome.Suggestion = value;
                        break;
                    case "forms":
                        outcome.FormsLoaded = ParseInt(value);
                        break;
                    case "total":
                        outcome.TotalForms = ParseInt(value);
                        break;
                    case "line":
                        if (value.Length > 0)
                        {
                            outcome.Line = ParseInt(value);
                        }
                        break;
                    case "column":
                        if (value.Length > 0)
                        {
                            outcome.Column = ParseInt(value);
                        }
                        break;
                    case "elapsed":
                        long elapsed;
                        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out elapsed);
                        outcome.ElapsedMs = elapsed;
                        break;
                    case "last":
                        outcome.LastValue = value;
                        break;
                    case "note":
                        outcome.Notes.Add(value);
                        break;
                }
            }

            return outcome;
        }

        public static string EncodeCompileResult(LispCompileResult result)
        {
            if (result == null)
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("success=").Append(result.Success ? "1" : "0").Append('\n');
            sb.Append("source=").Append(Escape(result.SourcePath)).Append('\n');
            sb.Append("output=").Append(Escape(result.OutputPath)).Append('\n');
            sb.Append("raw=").Append(Escape(result.RawMessage)).Append('\n');
            sb.Append("friendly=").Append(Escape(result.FriendlyMessage)).Append('\n');
            sb.Append("elapsed=").Append(result.ElapsedMs.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("created=").Append(result.OutputCreated ? "1" : "0").Append('\n');
            sb.Append("size=").Append(result.OutputSize.ToString(CultureInfo.InvariantCulture)).Append('\n');
            return sb.ToString();
        }

        public static LispCompileResult DecodeCompileResult(string payload)
        {
            LispCompileResult result = new LispCompileResult();
            if (string.IsNullOrEmpty(payload))
            {
                return result;
            }

            string[] lines = payload.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                string key = lines[i].Substring(0, eq).Trim();
                string value = Unescape(lines[i].Substring(eq + 1));
                switch (key.ToLowerInvariant())
                {
                    case "success":
                        result.Success = value == "1";
                        break;
                    case "source":
                        result.SourcePath = value;
                        break;
                    case "output":
                        result.OutputPath = value;
                        break;
                    case "raw":
                        result.RawMessage = value;
                        break;
                    case "friendly":
                        result.FriendlyMessage = value;
                        break;
                    case "elapsed":
                        long elapsed;
                        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out elapsed);
                        result.ElapsedMs = elapsed;
                        break;
                    case "created":
                        result.OutputCreated = value == "1";
                        break;
                    case "size":
                        long size;
                        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out size);
                        result.OutputSize = size;
                        break;
                }
            }

            return result;
        }

        private static int ParseInt(string value)
        {
            int parsed;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) ? parsed : 0;
        }

        /// <summary>把值压成单行，避免换行破坏 key=value 结构。</summary>
        public static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder(value.Length + 8);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\\')
                {
                    sb.Append("\\\\");
                }
                else if (c == '\r')
                {
                    // 丢掉 CR，只保留 LF 的转义。
                }
                else if (c == '\n')
                {
                    sb.Append("\\n");
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        public static string Unescape(string value)
        {
            if (string.IsNullOrEmpty(value) || value.IndexOf('\\') < 0)
            {
                return value ?? string.Empty;
            }

            StringBuilder sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\\' && i + 1 < value.Length)
                {
                    char next = value[i + 1];
                    if (next == 'n')
                    {
                        sb.Append('\n');
                        i++;
                        continue;
                    }
                    if (next == '\\')
                    {
                        sb.Append('\\');
                        i++;
                        continue;
                    }
                }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}

