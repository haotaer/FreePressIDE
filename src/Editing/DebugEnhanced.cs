using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/contrib/debug/browser/repl.ts
    //  参考: src/vs/workbench/contrib/debug/browser/debugConsole.ts
    //  参考: src/vs/workbench/contrib/debug/browser/debugSession.ts
    //
    //  Debug Enhancement: Debug Console + REPL + 变量检查器 +
    //  调用栈导航 + 条件断点求值
    // ════════════════════════════════════════════════════════════════

    /// <summary>REPL 输出类型。</summary>
    public enum ReplElementType { Expression, Result, Error, Command, Info, Log }

    /// <summary>REPL 元素。对应 VS Code 的 IReplElement。</summary>
    public sealed class ReplElement
    {
        public string Value { get; set; }
        public ReplElementType Type { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string Source { get; set; }
        public int? LineNumber { get; set; }
        public int? ColumnNumber { get; set; }
        public string Expression { get; set; }
        public List<ReplElement> Children { get; set; } = new List<ReplElement>();
    }

    /// <summary>
    /// Debug Console / REPL 服务。对应 VS Code 的 REPL 模型。
    /// 支持表达式求值、命令执行、历史导航、多行输入。
    /// </summary>
    public sealed class DebugConsoleEnhancedService
    {
        private static readonly Lazy<DebugConsoleEnhancedService> _instance = new Lazy<DebugConsoleEnhancedService>(() => new DebugConsoleEnhancedService());
        public static DebugConsoleEnhancedService Instance => _instance.Value;

        private readonly List<ReplElement> _elements = new List<ReplElement>();
        private readonly List<string> _history = new List<string>();
        private int _historyIndex = -1;
        private string _pendingInput = "";
        private readonly int _maxElements = 10000;
        private readonly int _maxHistory = 1000;

        public IReadOnlyList<ReplElement> Elements => _elements.ToList();
        public event Action<ReplElement> OnElementAdded;
        public event Action OnCleared;

        private DebugConsoleEnhancedService() { }

        /// <summary>添加输出元素。</summary>
        public void AddElement(ReplElement element)
        {
            _elements.Add(element);
            if (_elements.Count > _maxElements)
                _elements.RemoveRange(0, _elements.Count - _maxElements);
            OnElementAdded?.Invoke(element);
        }

        /// <summary>执行 REPL 表达式。</summary>
        public async Task<ReplElement> EvaluateAsync(string expression, DebugSession session)
        {
            AddElement(new ReplElement { Value = expression, Type = ReplElementType.Expression, Expression = expression });

            if (session == null)
            {
                var err = new ReplElement { Value = "没有活跃的调试会话", Type = ReplElementType.Error };
                AddElement(err);
                return err;
            }

            try
            {
                AddToHistory(expression);
                var result = await DoEvaluate(expression, session);
                AddElement(result);
                return result;
            }
            catch (Exception ex)
            {
                var err = new ReplElement { Value = ex.Message, Type = ReplElementType.Error };
                AddElement(err);
                return err;
            }
        }

        private Task<ReplElement> DoEvaluate(string expression, DebugSession session)
        {
            // 尝试在变量上下文中求值
            var result = new ReplElement { Type = ReplElementType.Result, Expression = expression };

            // 特殊命令
            if (expression.StartsWith(":"))
            {
                result.Type = ReplElementType.Command;
                result.Value = ExecuteCommand(expression, session);
                return Task.FromResult(result);
            }

            // 简单表达式求值
            if (expression.Contains("."))
            {
                // 属性访问: obj.prop
                var parts = expression.Split('.');
                var variable = session.Scopes.SelectMany(s => s.Variables)
                    .FirstOrDefault(v => v.Name == parts[0]);
                if (variable != null)
                {
                    result.Value = variable.Value;
                    result.Source = variable.Type;
                    return Task.FromResult(result);
                }
            }
            else
            {
                // 变量查找
                var variable = session.Scopes.SelectMany(s => s.Variables)
                    .FirstOrDefault(v => v.Name == expression);
                if (variable != null)
                {
                    result.Value = variable.Value;
                    result.Source = variable.Type;
                    return Task.FromResult(result);
                }
            }

            // 尝试数值求值
            if (double.TryParse(expression, out double num))
            {
                result.Value = num.ToString();
                return Task.FromResult(result);
            }

            result.Value = $"无法求值: {expression}";
            result.Type = ReplElementType.Error;
            return Task.FromResult(result);
        }

        private string ExecuteCommand(string command, DebugSession session)
        {
            var parts = command.Substring(1).Split(new[] { ' ' }, 2);
            var cmd = parts[0].ToLower();
            var arg = parts.Length > 1 ? parts[1] : "";

            return cmd switch
            {
                "vars" or "variables" => string.Join("\n", session.Scopes.SelectMany(s => s.Variables).Select(v => $"  {v.Name} = {v.Value} ({v.Type})")),
                "stack" or "callstack" => string.Join("\n", session.CallStack.Select((f, i) => $"  #{i} {f.Name} at {f.SourcePath}:{f.Line}")),
                "break" or "breakpoints" => string.Join("\n", session.Breakpoints.Select(b => $"  {b.File}:{b.Line} [{b.Kind}] {(b.Enabled ? "启用" : "禁用")}")),
                "clear" => ClearConsole(),
                "help" => "命令:\n  :vars - 显示所有变量\n  :stack - 显示调用栈\n  :break - 显示断点\n  :clear - 清空控制台",
                _ => $"未知命令: {cmd}（输入 :help 查看可用命令）"
            };
        }

        private string ClearConsole() { _elements.Clear(); OnCleared?.Invoke(); return "已清空"; }

        // ── 历史导航 ──

        private void AddToHistory(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return;
            _history.RemoveAll(h => h == input);
            _history.Add(input);
            if (_history.Count > _maxHistory) _history.RemoveAt(0);
            _historyIndex = _history.Count;
        }

        public string NavigateHistoryUp(string currentInput)
        {
            if (_history.Count == 0) return currentInput;
            if (_historyIndex == _history.Count) _pendingInput = currentInput;
            if (_historyIndex > 0) _historyIndex--;
            return _history[_historyIndex];
        }

        public string NavigateHistoryDown()
        {
            if (_history.Count == 0 || _historyIndex >= _history.Count - 1)
            {
                _historyIndex = _history.Count;
                return _pendingInput;
            }
            _historyIndex++;
            return _history[_historyIndex];
        }

        public IReadOnlyList<string> GetHistory() => _history.ToList();
        public void Clear() { _elements.Clear(); OnCleared?.Invoke(); }
    }

    // ── 变量检查器 ──

    /// <summary>变量检查器节点。对应 VS Code 的 IDebugVariable。</summary>
    public sealed class VariableInspectorNode
    {
        public string Name { get; set; }
        public string Value { get; set; }
        public string Type { get; set; }
        public string EvaluateName { get; set; }
        public List<VariableInspectorNode> Children { get; set; } = new List<VariableInspectorNode>();
        public bool HasChildren => Children.Count > 0;
        public bool IsExpanded { get; set; }
        public int ReferenceId { get; set; }
    }

    /// <summary>变量检查器服务。</summary>
    public sealed class VariableInspectorService
    {
        private static readonly Lazy<VariableInspectorService> _instance = new Lazy<VariableInspectorService>(() => new VariableInspectorService());
        public static VariableInspectorService Instance => _instance.Value;

        private VariableInspectorService() { }

        /// <summary>从调试会话构建变量树。</summary>
        public List<VariableInspectorNode> BuildVariableTree(DebugSession session)
        {
            var nodes = new List<VariableInspectorNode>();
            if (session?.Scopes == null) return nodes;

            foreach (var scope in session.Scopes)
            {
                var scopeNode = new VariableInspectorNode
                {
                    Name = scope.Name,
                    Value = $"[{scope.Variables.Count} 个变量]",
                    Type = "Scope",
                    IsExpanded = true,
                    Children = scope.Variables.Select(v => new VariableInspectorNode
                    {
                        Name = v.Name,
                        Value = v.Value,
                        Type = v.Type,
                        EvaluateName = v.EvaluateName ?? v.Name
                    }).ToList()
                };
                nodes.Add(scopeNode);
            }

            return nodes;
        }

        /// <summary>展开变量的子属性。</summary>
        public List<VariableInspectorNode> ExpandVariable(VariableInspectorNode node, DebugSession session)
        {
            if (node == null || !node.HasChildren) return new List<VariableInspectorNode>();
            node.IsExpanded = true;
            return node.Children;
        }

        /// <summary>设置变量值。</summary>
        public bool SetVariable(string name, string value, DebugSession session)
        {
            if (session?.Scopes == null) return false;
            var variable = session.Scopes.SelectMany(s => s.Variables).FirstOrDefault(v => v.Name == name);
            if (variable == null) return false;
            variable.Value = value;
            return true;
        }
    }

    // ── 调用栈导航 ──

    /// <summary>调用栈帧。扩展 StackFrame 增加源代码定位。</summary>
    public sealed class CallStackFrame
    {
        public int FrameId { get; set; }
        public string FunctionName { get; set; }
        public string SourcePath { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public string Module { get; set; }
        public bool SourceAvailable => !string.IsNullOrEmpty(SourcePath) && File.Exists(SourcePath);
        public string DisplayText => $"{FunctionName} at {Path.GetFileName(SourcePath ?? "?")}:{Line}";
    }

    /// <summary>调用栈服务。对应 VS Code 的 CallStack。</summary>
    public sealed class CallStackService
    {
        private static readonly Lazy<CallStackService> _instance = new Lazy<CallStackService>(() => new CallStackService());
        public static CallStackService Instance => _instance.Value;

        private readonly List<CallStackFrame> _frames = new List<CallStackFrame>();
        private int _currentFrameIndex;

        public IReadOnlyList<CallStackFrame> Frames => _frames.ToList();
        public CallStackFrame CurrentFrame => _currentFrameIndex >= 0 && _currentFrameIndex < _frames.Count ? _frames[_currentFrameIndex] : null;
        public event Action<CallStackFrame> OnCurrentFrameChanged;

        private CallStackService() { }

        public void UpdateFrames(List<CallStackFrame> frames)
        {
            _frames.Clear();
            if (frames != null) _frames.AddRange(frames);
            _currentFrameIndex = _frames.Count > 0 ? 0 : -1;
            OnCurrentFrameChanged?.Invoke(CurrentFrame);
        }

        public void SetCurrentFrame(int index)
        {
            if (index >= 0 && index < _frames.Count)
            {
                _currentFrameIndex = index;
                OnCurrentFrameChanged?.Invoke(CurrentFrame);
            }
        }

        public CallStackFrame NextFrame() { if (_currentFrameIndex < _frames.Count - 1) SetCurrentFrame(_currentFrameIndex + 1); return CurrentFrame; }
        public CallStackFrame PreviousFrame() { if (_currentFrameIndex > 0) SetCurrentFrame(_currentFrameIndex - 1); return CurrentFrame; }
    }

    // ── 条件断点求值器 ──

    /// <summary>条件断点求值器。对应 VS Code 的 ConditionalBreakpoint。</summary>
    public sealed class ConditionalBreakpointEvaluator
    {
        private static readonly Lazy<ConditionalBreakpointEvaluator> _instance = new Lazy<ConditionalBreakpointEvaluator>(() => new ConditionalBreakpointEvaluator());
        public static ConditionalBreakpointEvaluator Instance => _instance.Value;
        private ConditionalBreakpointEvaluator() { }

        /// <summary>评估条件断点表达式。</summary>
        public bool Evaluate(AdvancedBreakpoint bp, DebugSession session)
        {
            if (bp == null || bp.Kind != BreakpointKind.Conditional || string.IsNullOrEmpty(bp.Condition))
                return true;

            var condition = bp.Condition.Trim();

            // 命中计数断点
            if (bp.Kind == BreakpointKind.Source && bp.HitCount > 0)
            {
                // 需要跟踪命中次数，这里简化为总是返回 true
                return true;
            }

            // 日志断点不中断
            if (bp.Kind == BreakpointKind.Logpoint)
                return false;

            // 简单条件求值
            try
            {
                // 支持 ==, !=, >, <, >=, <=
                var operators = new[] { "==", "!=", ">=", "<=", ">", "<" };
                foreach (var op in operators)
                {
                    var idx = condition.IndexOf(op);
                    if (idx > 0)
                    {
                        var left = condition.Substring(0, idx).Trim();
                        var right = condition.Substring(idx + op.Length).Trim();

                        var leftVal = ResolveValue(left, session);
                        var rightVal = ResolveValue(right, session);

                        return op switch
                        {
                            "==" => AreEqual(leftVal, rightVal),
                            "!=" => !AreEqual(leftVal, rightVal),
                            ">=" => CompareNumbers(leftVal, rightVal) >= 0,
                            "<=" => CompareNumbers(leftVal, rightVal) <= 0,
                            ">" => CompareNumbers(leftVal, rightVal) > 0,
                            "<" => CompareNumbers(leftVal, rightVal) < 0,
                            _ => false
                        };
                    }
                }

                // 布尔表达式
                var val = ResolveValue(condition, session);
                return val?.ToLower() == "true" || val == "1";
            }
            catch
            {
                return false;
            }
        }

        private string ResolveValue(string expr, DebugSession session)
        {
            expr = expr.Trim();

            // 字符串字面量
            if ((expr.StartsWith("\"") && expr.EndsWith("\"")) || (expr.StartsWith("'") && expr.EndsWith("'")))
                return expr.Substring(1, expr.Length - 2);

            // 数值
            if (double.TryParse(expr, out double num)) return num.ToString();

            // 变量
            if (session?.Scopes != null)
            {
                var variable = session.Scopes.SelectMany(s => s.Variables).FirstOrDefault(v => v.Name == expr);
                if (variable != null) return variable.Value;
            }

            return expr;
        }

        private static bool AreEqual(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        private static int CompareNumbers(string a, string b)
        {
            if (double.TryParse(a, out double da) && double.TryParse(b, out double db))
                return da.CompareTo(db);
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>格式化日志断点消息。</summary>
        public string FormatLogMessage(AdvancedBreakpoint bp, DebugSession session)
        {
            if (bp == null || string.IsNullOrEmpty(bp.LogMessage)) return "";
            var msg = bp.LogMessage;
            // 替换 {variable} 占位符
            var regex = new Regex(@"\{(\w+)\}");
            msg = regex.Replace(msg, m =>
            {
                var varName = m.Groups[1].Value;
                if (session?.Scopes != null)
                {
                    var variable = session.Scopes.SelectMany(s => s.Variables).FirstOrDefault(v => v.Name == varName);
                    if (variable != null) return variable.Value;
                }
                return m.Value;
            });
            return msg;
        }
    }

    // ── Debug 适配器协议消息 ──

    /// <summary>DAP 消息类型。对应 VS Code 的 DebugProtocol。</summary>
    public enum DapMessageType { Request, Response, Event }

    /// <summary>DAP 请求命令。</summary>
    public sealed class DapRequest
    {
        public string Command { get; set; }
        public Dictionary<string, object> Arguments { get; set; } = new Dictionary<string, object>();
    }

    /// <summary>DAP 响应。</summary>
    public sealed class DapResponse
    {
        public bool Success { get; set; } = true;
        public string Message { get; set; }
        public Dictionary<string, object> Body { get; set; } = new Dictionary<string, object>();
    }

    /// <summary>
    /// Debug 适配器协议客户端。对应 VS Code 的 DebugAdapter。
    /// 通过 stdio 与调试适配器进程通信。
    /// </summary>
    public sealed class DebugAdapterClient : IDisposable
    {
        private Process _adapterProcess;
        private readonly StringBuilder _outputBuffer = new StringBuilder();
        private int _sequenceId = 1;

        public event Action<string> OnEvent;
        public bool IsConnected => _adapterProcess != null && !_adapterProcess.HasExited;

        /// <summary>启动调试适配器进程。</summary>
        public bool Launch(string adapterPath, string args = null)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = adapterPath,
                    Arguments = args ?? "",
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                _adapterProcess = new Process { StartInfo = psi, EnableRaisingEvents = true };
                _adapterProcess.OutputDataReceived += (s, e) => { if (e.Data != null) OnEvent?.Invoke(e.Data); };
                _adapterProcess.Start();
                _adapterProcess.BeginOutputReadLine();
                return true;
            }
            catch { return false; }
        }

        /// <summary>发送 DAP 请求。</summary>
        public DapResponse SendRequest(DapRequest request)
        {
            if (!IsConnected) return new DapResponse { Success = false, Message = "未连接" };

            var seq = _sequenceId++;
            var json = System.Text.Json.JsonSerializer.Serialize(new
            {
                seq,
                type = "request",
                command = request.Command,
                arguments = request.Arguments
            });
            var header = $"Content-Length: {Encoding.UTF8.GetByteCount(json)}\r\n\r\n";

            try
            {
                _adapterProcess.StandardInput.Write(header + json);
                _adapterProcess.StandardInput.Flush();
                return new DapResponse { Success = true };
            }
            catch (Exception ex)
            {
                return new DapResponse { Success = false, Message = ex.Message };
            }
        }

        public void Dispose()
        {
            try { _adapterProcess?.Kill(); _adapterProcess?.Dispose(); } catch { }
        }
    }
}
