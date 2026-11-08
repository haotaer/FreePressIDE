using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using FreePress.LispDebugger.Core;
using FreePressIde.Debug;
using FreePressIde.Editing;

namespace FreePressIde.Lisp
{
    /// <summary>一个 LISP 断点：行号 + 可选条件表达式（LISP 写法，如 <c>(&gt; n 5)</c>）。</summary>
    public sealed class LispBreak
    {
        public int Line;
        public string Condition;
    }

    /// <summary>暂停现场：由调试线程算出，交给 UI 线程渲染。</summary>
    public sealed class LispDebugPause
    {
        public string File;
        public int Line;
        public bool IsStep;
        public int HitCount;
        public string Locals;
        public string Stack;
        /// <summary>断点行 API 在当前 CAD 目标版本下的兼容性提示（可能为空）。</summary>
        public string ApiVersionWarnings;
    }

    /// <summary>
    /// 工程级 LISP 调试会话：与 C# 调试对齐的一套动作（开始/继续/单步/停止），
    /// 但跑在 IDE 进程内的 LispCore 解释器上，不需要 AutoCAD。
    ///
    /// 要点：
    ///   · 按工程声明顺序逐个加载文件（依赖顺序即加载顺序），KeepEnvironment 让后面的文件能调用前面定义的函数；
    ///   · 每个文件加载前把编辑器里的断点写进解释器（解释器的断点集合是"当前文件"维度，逐文件设置即等价于按文件断点）；
    ///   · 命中时高亮编辑器当前行，并把局部变量/调用栈交给 UI。
    /// </summary>
    public sealed class LispDebugSession
    {
        private readonly LispInterpreter _interp = LispInterpreter.Current;
        private readonly ManualResetEventSlim _gate = new ManualResetEventSlim(false);
        private readonly HashSet<int> _conditionalLines = new HashSet<int>();

        private LispBreakEventArgs _pauseArgs;
        private Thread _worker;
        private volatile bool _stopRequested;
        private volatile bool _running;
        private volatile bool _paused;

        /// <summary>执行过程中的普通输出（加载进度、返回值）。</summary>
        public event Action<string> Output;
        /// <summary>断点/单步命中。</summary>
        public event Action<LispDebugPause> Paused;
        /// <summary>会话结束（参数是结束说明）。</summary>
        public event Action<string> Finished;

        public bool IsRunning { get { return _running; } }
        public bool IsPaused { get { return _paused; } }

        /// <summary>
        /// 出错时中断（对应 VS Code AutoLISP 扩展的 "Break on Error"）：
        /// 某个顶层 form 求值报错时暂停，界面能看到调用栈/监视，点"继续"才处理下一个文件。
        /// </summary>
        public bool BreakOnError { get; set; }

        /// <summary>
        /// 启动会话。files 为按加载顺序排列的源码；readText 用于取"编辑器里的最新内容"（可为 null，则读磁盘）。
        /// 返回 false 表示已有会话在跑。
        /// </summary>
        public bool Start(
            IList<string> files,
            string startupCommand,
            IDictionary<string, List<LispBreak>> breakpoints,
            Func<string, string> readText,
            bool tolerant = true)
        {
            if (_running)
            {
                return false;
            }
            List<string> fileList = (files ?? new List<string>())
                .Where(f => !string.IsNullOrEmpty(f) && File.Exists(f))
                .ToList();
            if (fileList.Count == 0)
            {
                return false;
            }

            _running = true;
            _stopRequested = false;
            _paused = false;
            _worker = new Thread(() => RunWorker(fileList, startupCommand, breakpoints, readText, tolerant))
            {
                IsBackground = true,
                Name = "LispDebugSession"
            };
            _worker.Start();
            return true;
        }

        private void RunWorker(
            List<string> files,
            string startupCommand,
            IDictionary<string, List<LispBreak>> breakpoints,
            Func<string, string> readText,
            bool tolerant)
        {
            string endReason = "执行完成。";
            HashSet<string> skipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                _interp.KeepEnvironment = true;
                // 真实工程每个文件都会调用 vl-load-com / princ / command 这类 CAD 专有函数，
                // 严格模式会在第一处中断，工程级加载根本跑不完 —— 所以默认宽松放行并汇总提示。
                _interp.TolerantMode = tolerant;
                _interp.UnsupportedHandler = name =>
                {
                    lock (skipped) { skipped.Add(name); }
                };
                _interp.BeginSession(files[0]);
                _interp.PauseHandler = OnPause;

                int breakTotal = breakpoints == null ? 0 : breakpoints.Sum(kv => kv.Value == null ? 0 : kv.Value.Count);
                Emit("▶ 调试开始：" + files.Count + " 个文件，断点 " + breakTotal + " 个");

                for (int i = 0; i < files.Count; i++)
                {
                    if (_stopRequested)
                    {
                        endReason = "已停止。";
                        break;
                    }
                    string file = files[i];
                    string text;
                    try
                    {
                        text = readText != null ? readText(file) : File.ReadAllText(file);
                    }
                    catch (Exception ex)
                    {
                        Emit("⚠ 读取失败 " + Path.GetFileName(file) + ": " + ex.Message);
                        continue;
                    }
                    if (text == null)
                    {
                        continue;
                    }

                    ApplyBreakpoints(file, breakpoints);

                    Emit("▶ 加载 " + Path.GetFileName(file));
                    string result = _interp.ExecuteText(text, file);
                    if (_stopRequested)
                    {
                        endReason = "已停止。";
                        break;
                    }
                    if (!string.IsNullOrEmpty(result) && result != "nil" && !result.StartsWith("错误", StringComparison.Ordinal))
                    {
                        Emit("   ↳ " + result);
                    }
                    else if (result != null && result.StartsWith("错误", StringComparison.Ordinal))
                    {
                        Emit("   ✖ " + result);
                        if (BreakOnError && !_stopRequested)
                        {
                            RaiseErrorPause(file, result);
                        }
                    }
                }

                if (!_stopRequested && !string.IsNullOrWhiteSpace(startupCommand))
                {
                    string expr = startupCommand.Trim();
                    if (!expr.StartsWith("(", StringComparison.Ordinal))
                    {
                        // 允许直接写命令名 c:free-cmdx 或函数名 free:main
                        expr = "(" + expr + ")";
                    }
                    Emit("▶ 执行入口: " + expr);
                    string result = _interp.ExecuteText(expr, files[files.Count - 1]);
                    Emit("   ↳ " + (string.IsNullOrEmpty(result) ? "ok" : result));
                }
            }
            catch (Exception ex)
            {
                endReason = "调试异常：" + ex.Message;
                Emit("✖ " + endReason);
            }
            finally
            {
                try { _interp.EndSession(); } catch { }
                _interp.PauseHandler = null;
                _interp.UnsupportedHandler = null;
                _interp.TolerantMode = false;
                _interp.KeepEnvironment = false;
                if (skipped.Count > 0)
                {
                    Emit("⚠ 已跳过 " + skipped.Count + " 个 CAD 专有函数（本解释器不模拟，按 nil 放行）："
                        + string.Join(", ", skipped.OrderBy(x => x).Take(12))
                        + (skipped.Count > 12 ? " …" : ""));
                }
                _paused = false;
                _running = false;
                _gate.Reset();
                if (_stopRequested)
                {
                    endReason = "已停止。";
                }
                try { Finished?.Invoke(endReason); } catch { }
            }
        }

        private void ApplyBreakpoints(string file, IDictionary<string, List<LispBreak>> breakpoints)
        {
            // 解释器的条件断点是"行号"维度，换文件前必须清掉上一文件设的条件，否则会串行。
            foreach (int line in _conditionalLines)
            {
                try { _interp.SetBreakCondition(line, null); } catch { }
            }
            _conditionalLines.Clear();

            List<LispBreak> list = null;
            if (breakpoints != null)
            {
                string target = NormalizePath(file);
                foreach (KeyValuePair<string, List<LispBreak>> kv in breakpoints)
                {
                    if (string.Equals(NormalizePath(kv.Key), target, StringComparison.OrdinalIgnoreCase))
                    {
                        list = kv.Value;
                        break;
                    }
                }
            }
            _interp.SetBreakLines(list == null ? new int[0] : list.Select(b => b.Line).ToArray());
            if (list != null)
            {
                foreach (LispBreak b in list)
                {
                    if (!string.IsNullOrEmpty(b.Condition))
                    {
                        try
                        {
                            _interp.SetBreakCondition(b.Line, b.Condition);
                            _conditionalLines.Add(b.Line);
                        }
                        catch { }
                    }
                }
            }
        }

        private void OnPause(LispBreakEventArgs args)
        {
            if (_stopRequested)
            {
                args.Action = LispBreakAction.Stop;
                return;
            }
            _pauseArgs = args;
            _paused = true;

            LispDebugPause pause = new LispDebugPause
            {
                File = args.FilePath,
                Line = args.Line,
                IsStep = args.IsStep,
                HitCount = args.HitCount
            };
            try
            {
                var locals = args.Variables ?? new List<LispVariable>();
                // 只展示"变量"，函数定义（#<函数 xxx>）对调试没用，工程级加载一次能有几百个
                List<LispVariable> shown = locals
                    .Where(v => v != null && !(v.Value ?? string.Empty).StartsWith("#<函数", StringComparison.Ordinal))
                    .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                int hidden = locals.Count - shown.Count;
                StringBuilder sb = new StringBuilder();
                int limit = Math.Min(shown.Count, 200);
                for (int i = 0; i < limit; i++)
                {
                    sb.AppendLine(shown[i].Name + " = " + shown[i].Value);
                }
                if (shown.Count == 0 && hidden == 0)
                {
                    sb.AppendLine("（无局部变量）");
                }
                if (hidden > 0)
                {
                    sb.AppendLine("（另有 " + hidden + " 个函数定义未显示）");
                }
                pause.Locals = sb.ToString().TrimEnd();
            }
            catch
            {
                pause.Locals = "（读取失败）";
            }
            try
            {
                var stack = _interp.GetStack();
                pause.Stack = stack == null || stack.Count == 0 ? "（空）" : string.Join(Environment.NewLine, stack);
            }
            catch
            {
                pause.Stack = "（读取失败）";
            }

            // 暂停时顺带检查断点行 API 与当前 CAD 目标版本是否匹配。
            try
            {
                List<string> warnings = CadDebugSupport.CheckPauseLine(args.FilePath, args.Line, CadApiProfile.Current);
                if (warnings.Count > 0)
                {
                    pause.ApiVersionWarnings = string.Join(Environment.NewLine, warnings);
                    Action<string> output = Output;
                    if (output != null)
                    {
                        foreach (string warning in warnings)
                        {
                            try { output("[CAD 版本] " + warning); } catch { }
                        }
                    }
                }
            }
            catch
            {
                // 版本检查失败不应影响调试
            }

            try { Paused?.Invoke(pause); } catch { }

            _gate.Reset();
            _gate.Wait();          // 阻塞调试线程，等待 继续 / 单步 / 停止
            _paused = false;
            if (args.Action == LispBreakAction.Stop)
            {
                _stopRequested = true;
            }
        }

        /// <summary>错误中断：拿不到断点事件，只能给"错误信息 + 当前调用栈"，然后等同一次暂停的继续/停止。</summary>
        private void RaiseErrorPause(string file, string error)
        {
            _pauseArgs = null;
            _paused = true;
            var pause = new LispDebugPause
            {
                File = file,
                Line = 0,
                IsStep = false,
                HitCount = 0,
                Locals = "（错误中断）" + error
            };
            try
            {
                var stack = _interp.GetStack();
                pause.Stack = stack == null || stack.Count == 0
                    ? "（空）"
                    : string.Join(Environment.NewLine, stack);
            }
            catch
            {
                pause.Stack = "（读取失败）";
            }
            try { Paused?.Invoke(pause); } catch { }

            _gate.Reset();
            _gate.Wait();
            _paused = false;
        }

        public void Continue()        {
            if (!_running)
            {
                return;
            }
            if (_pauseArgs != null)
            {
                _pauseArgs.ContinueWithStep = false;
                _pauseArgs.Action = LispBreakAction.Continue;
            }
            _gate.Set();
        }

        public void Step()
        {
            if (!_running)
            {
                return;
            }
            if (_pauseArgs != null)
            {
                _pauseArgs.ContinueWithStep = true;
                _pauseArgs.Action = LispBreakAction.Continue;
            }
            _gate.Set();
        }

        /// <summary>停止：暂停中直接停；运行中请求在下一个顶层 form 处停。</summary>
        public void Stop()
        {
            if (!_running)
            {
                return;
            }
            _stopRequested = true;
            if (_pauseArgs != null)
            {
                _pauseArgs.Action = LispBreakAction.Stop;
            }
            _gate.Set();
            try { _interp.RequestPause(); } catch { }
        }

        private void Emit(string message)
        {
            try { Output?.Invoke(message); } catch { }
        }

        /// <summary>
        /// 路径归一化：编辑器里 FilePath 可能是 "D:/x/y.lsp"，工程文件里是 "D:\x\y.lsp"，
        /// 不归一化会导致"断点明明设了却不命中"。
        /// </summary>
        public static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }
            try
            {
                return Path.GetFullPath(path).Replace('/', '\\');
            }
            catch
            {
                return path.Replace('/', '\\');
            }
        }
    }
}
