using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FreePress.Debugger.Core
{
    /// <summary>
    /// 路线 A：自研 AutoLISP 求值器（调试用）。
    ///
    /// 内置 AutoLISP 解释器由 AutoCAD 提供，无法外部读取调用栈 / 逐句控流；
    /// 本求值器是纯 .NET 实现，用于调试“纯计算逻辑”的 AutoLISP：
    ///   · 单步 / 暂停 / 继续
    ///   · 调用栈（函数调用帧，每帧 文件:行号 + 函数名 + 局部变量）
    ///   · 局部变量面板
    ///   · 断点条件 / 命中计数 / 日志断点
    ///   · 悬停变量实时求值
    ///
    /// 边界（诚实说明）：涉及 CAD 图形/数据库/交互命令的函数（command、getpoint、ssget、
    /// entget、entmake 等）本求值器不模拟，返回“调试器不支持的命令函数”，请用 CAD 内置
    /// 解释器执行。本求值器适合调试算术、字符串、列表等纯逻辑代码。
    ///
    /// 与编辑器桥对接：LispBridgeHost 的 debug / locals / stack 请求优先取本会话数据。
    /// </summary>
    public sealed class LispInterpreter
    {
        public static readonly LispInterpreter Current = new LispInterpreter();

        // ------------------------------------------------------------------
        // 值约定
        //   null        = nil
        //   true        = T
        //   double      = 数字
        //   string      = 字符串值（不再区分“符号”与“字符串”，求值时按值参与）
        //   List<object>= 列表
        //   UserFunction= 用户 defun/lambda
        // ------------------------------------------------------------------

        private sealed class UserFunction
        {
            public string Name;
            public List<string> Params = new List<string>();      // 形式参数
            public List<string> Locals = new List<string>();      // / 局部变量
            public List<string> Body = new List<string>();        // 原始 body 文本
            public List<object> BodyNodes = new List<object>();   // 原始 body 节点（保留行/列）
            public string FilePath;
            public int Line;
        }

        /// <summary>带源码位置的列表节点：解析后仍记得自己从哪一行哪一列开始。</summary>
        private sealed class LispList : List<object>
        {
            public int Line;
            public int Column;
        }

        /// <summary>字符串字面量（带引号），与符号（裸 string）区分，求值时自求值。</summary>
        private sealed class LispStringValue
        {
            public readonly string Value;
            public LispStringValue(string value) { Value = value ?? string.Empty; }
        }

        private sealed class Env
        {
            public readonly Dictionary<string, object> Vars = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            public readonly Env Parent;
            public Env(Env parent) { Parent = parent; }

            public object Get(string name)
            {
                for (Env e = this; e != null; e = e.Parent)
                {
                    object v;
                    if (e.Vars.TryGetValue(name, out v))
                    {
                        return v;
                    }
                }
                return null;
            }

            public bool Contains(string name)
            {
                for (Env e = this; e != null; e = e.Parent)
                {
                    if (e.Vars.ContainsKey(name))
                    {
                        return true;
                    }
                }
                return false;
            }

            public void Set(string name, object value)
            {
                for (Env e = this; e != null; e = e.Parent)
                {
                    if (e.Vars.ContainsKey(name))
                    {
                        e.Vars[name] = value;
                        return;
                    }
                }
                Vars[name] = value;
            }

            public void Define(string name, object value)
            {
                Vars[name] = value;
            }
        }

        // ------------------------------------------------------------------
        // 调试会话状态
        // ------------------------------------------------------------------

        /// <summary>
        /// 宽松模式：遇到本求值器不模拟的 CAD 专有函数（vl-load-com / princ / command / findfile …）不抛异常，
        /// 按 nil 继续执行。用于"整工程按加载顺序跑一遍"——真实工程几乎每个文件都会调用这类函数，
        /// 严格模式会在第一处就中断，导致工程级调试完全跑不起来。默认 false（单文件解释保持严格）。
        /// </summary>
        public bool TolerantMode { get; set; }

        /// <summary>宽松模式下被跳过的函数名回调（宿主用来汇总提示）。</summary>
        public Action<string> UnsupportedHandler { get; set; }

        private object SkipUnsupported(string name)
        {
            Action<string> handler = UnsupportedHandler;
            if (handler != null)
            {
                try { handler(name); } catch { }
            }
            return null;
        }

        private bool _sessionActive;
        private string _sessionFile;

        /// <summary>
        /// true 时多次 ExecuteText 共用同一个求值环境（项目级调试：先按顺序 load 各文件，
        /// 再执行入口命令，后一个文件能调用前一个文件定义的函数）。
        /// 默认 false，单文件解释器行为不变。
        /// </summary>
        public bool KeepEnvironment { get; set; }

        private Env _sessionEnv;
        // 断点键 = 归一化路径 + "|" + 行号。以前只有行号：跨文件时第 42 行互相串号，
        // 而且每加载一个文件就整表覆盖一次，调入口命令时只剩最后一个文件的断点生效。
        private readonly HashSet<string> _breakPoints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _breakConditions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _breakHits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _logBreakPoints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private readonly List<LispFrame> _stack = new List<LispFrame>();
        private LispStepKind _stepMode = LispStepKind.None;   // 下一次该按哪种方式停
        private int _stepDepth;                              // 发起步进时的栈深
        private int _lastPauseDepth;                          // 最近一次暂停的栈深
        private bool _pauseRequested;
        private bool _stopped;
        private List<LispLocalVar> _lastPauseLocals = new List<LispLocalVar>();

        /// <summary>当前求值中的语句位置（供调用栈/局部变量）。</summary>
        private string _currentFile = string.Empty;
        private int _currentLine;

        /// <summary>最近一次求值真正走到的位置（异常定位靠它，比 _currentLine 更准）。</summary>
        private string _evalFile = string.Empty;
        private int _evalLine;
        private int _evalColumn = 1;

        /// <summary>最近一次运行的错误（带文件/行/列/函数/调用栈）。没有错误时为 null。</summary>
        public LispRuntimeIssue LastError { get; private set; }

        /// <summary>出错那一刻的调用栈快照（最内层在前）。</summary>
        private readonly List<string> _errorStack = new List<string>();

        /// <summary>会话中暂停/步进时，由宿主弹窗决定动作（读 args.Action / args.ContinueWithStep）。</summary>
        public Action<LispBreakEventArgs> PauseHandler { get; set; }

        public sealed class LispFrame
        {
            public string FilePath;
            public int Line;
            public string FunctionName;
            public List<LispLocalVar> Locals = new List<LispLocalVar>();
        }

        public sealed class LispLocalVar
        {
            public string Name;
            public string Value;
        }

        public bool SessionActive { get { return _sessionActive; } }
        public string SessionFile { get { return _sessionFile; } }
        public int PausedLine { get { return _currentLine; } }
        public string PausedFile { get { return _currentFile; } }

        // ------------------------------------------------------------------
        // 会话管理
        // ------------------------------------------------------------------

        public void BeginSession(string filePath)
        {
            _sessionActive = true;
            _sessionFile = filePath ?? string.Empty;
            _breakPoints.Clear();
            _breakConditions.Clear();
            _breakHits.Clear();
            _logBreakPoints.Clear();
            _stack.Clear();
            _stepMode = LispStepKind.None;
            _stepDepth = 0;
            _lastPauseDepth = 0;
            _pauseRequested = false;
            _stopped = false;
            _currentFile = _sessionFile;
            _currentLine = 0;
            _sessionEnv = null;
            _lastPauseLocals = new List<LispLocalVar>();
        }

        public void EndSession()
        {
            _sessionActive = false;
            _stack.Clear();
            _lastPauseLocals = new List<LispLocalVar>();
        }

        /// <summary>断点键：路径归一化 + 行号。</summary>
        public static string BreakKey(string file, int line)
        {
            string path = string.IsNullOrEmpty(file) ? string.Empty : file.Replace('/', '\\').ToLowerInvariant();
            return path + "|" + line;
        }

        /// <summary>按"当前会话文件"装断点（老接口，单文件场景用）。</summary>
        public void SetBreakLines(IEnumerable<int> lines)
        {
            _breakPoints.Clear();
            if (lines != null)
            {
                foreach (int l in lines)
                {
                    if (l > 0)
                    {
                        _breakPoints.Add(BreakKey(_sessionFile, l));
                    }
                }
            }
        }

        /// <summary>一次装全工程的断点（键 = 文件路径，值 = 行号集合），不再逐文件覆盖。</summary>
        public void SetBreakpoints(IDictionary<string, List<int>> byFile)
        {
            _breakPoints.Clear();
            if (byFile == null)
            {
                return;
            }
            foreach (KeyValuePair<string, List<int>> kv in byFile)
            {
                if (kv.Value == null)
                {
                    continue;
                }
                foreach (int line in kv.Value)
                {
                    if (line > 0)
                    {
                        _breakPoints.Add(BreakKey(kv.Key, line));
                    }
                }
            }
        }

        public void SetBreakCondition(int line, string condition)
        {
            SetBreakCondition(_sessionFile, line, condition);
        }

        public void SetBreakCondition(string file, int line, string condition)
        {
            if (line <= 0)
            {
                return;
            }
            string key = BreakKey(file, line);
            if (string.IsNullOrEmpty(condition))
            {
                _breakConditions.Remove(key);
            }
            else
            {
                _breakConditions[key] = condition;
            }
        }

        public void SetLogBreak(int line, bool isLog)
        {
            if (line <= 0)
            {
                return;
            }
            string key = BreakKey(_sessionFile, line);
            if (isLog)
            {
                _logBreakPoints.Add(key);
            }
            else
            {
                _logBreakPoints.Remove(key);
            }
        }

        /// <summary>老接口：等价于"步过"（不进入被调函数）。</summary>
        public void RequestStep() { RequestStepOver(); }

        public void RequestStepIn()
        {
            _stepMode = LispStepKind.In;
            _stepDepth = _lastPauseDepth;
            _pauseRequested = false;
        }

        public void RequestStepOver()
        {
            _stepMode = LispStepKind.Over;
            _stepDepth = _lastPauseDepth;
            _pauseRequested = false;
        }

        public void RequestStepOut()
        {
            _stepMode = LispStepKind.Out;
            _stepDepth = _lastPauseDepth;
            _pauseRequested = false;
        }

        public void RequestPause() { _pauseRequested = true; }

        public void RequestContinue()
        {
            _stepMode = LispStepKind.None;
            _pauseRequested = false;
        }

        /// <summary>当前是否处于"等着下一步停在哪"的状态（运行中点单步要能告知用户）。</summary>
        public bool IsWaitingForStep { get { return _stepMode != LispStepKind.None; } }

        // ------------------------------------------------------------------
        // 供桥读取：局部变量 / 调用栈 / 表达式求值
        // ------------------------------------------------------------------

        public List<LispLocalVar> GetLocals()
        {
            if (_stack.Count > 0)
            {
                return _stack[_stack.Count - 1].Locals;
            }
            if (_lastPauseLocals.Count > 0)
            {
                return _lastPauseLocals;
            }
            return SnapshotLocals();
        }

        public List<string> GetStack()
        {
            List<string> lines = new List<string>();
            for (int i = _stack.Count - 1; i >= 0; i--)
            {
                LispFrame frame = _stack[i];
                string text = (frame.FilePath ?? string.Empty) + ":" +
                    frame.Line.ToString(CultureInfo.InvariantCulture);
                if (!string.IsNullOrEmpty(frame.FunctionName))
                {
                    text += "  " + frame.FunctionName;
                }
                lines.Add(text);
            }
            if (lines.Count == 0)
            {
                lines.Add((_currentFile ?? string.Empty) + ":" +
                    _currentLine.ToString(CultureInfo.InvariantCulture));
            }
            return lines;
        }

        /// <summary>在“当前帧环境”中求值一个表达式（悬停变量实时求值）。</summary>
        public string EvaluateExpression(string expression)
        {
            try
            {
                Env env = _stackEnv ?? _globalEnv;
                object result = Eval(ParseOne(expression), env, _currentFile, _currentLine, null, 0);
                return ToDisplay(result);
            }
            catch (Exception ex)
            {
                return "错误: " + ex.Message;
            }
        }

        // ------------------------------------------------------------------
        // 顶层执行（逐 form，可暂停/单步）
        // ------------------------------------------------------------------

        /// <summary>执行一段 AutoLISP 源码；返回最后一次顶层 form 的值（显示文本）。</summary>
        public string ExecuteText(string text, string filePath)
        {
            if (!_sessionActive)
            {
                BeginSession(filePath ?? string.Empty);
            }
            _currentFile = filePath ?? _sessionFile;
            _stopped = false;
            // 项目级调试：保留同一环境，实现"多文件依次加载、互相调用"。
            Env env = KeepEnvironment
                ? (_sessionEnv ?? (_sessionEnv = new Env(_globalEnv)))
                : new Env(_globalEnv);
            _stackEnv = env;
            _stack.Clear();

            List<object> forms = ParseAll(text);
            // 顶层表单的起始偏移：断点行号必须按"表单真正开始的位置"算。
            // 以前用"首原子文本向前搜索"，一个 `(c:cmd)` 调用会被算到同名的 defun 行上，
            // 于是断点设在第 7 行却永远不命中。
            List<int> formStarts = TopLevelFormOffsets(text);
            _errorStack.Clear();
            LastError = null;
            string last = "nil";
            try
            {
                for (int i = 0; i < forms.Count; i++)
                {
                    if (_stopped)
                    {
                        break;
                    }
                    int line = i < formStarts.Count ? 1 + CountLines(text.Substring(0, formStarts[i])) : 1;
                    CheckPause(line);
                    if (_stopped)
                    {
                        break;
                    }
                    object value = Eval(forms[i], env, _currentFile, line, null, 0);
                    last = ToDisplay(value);
                }
            }
            catch (LispStopException)
            {
                LastError = null;
                return "（调试已停止）";
            }
            catch (Exception ex)
            {
                // 任何异常都必须带着"文件/行/函数/调用栈"回到界面，不能再只回一句红字。
                LastError = BuildRuntimeIssue(ex, _currentFile);
                return "错误: " + LastError.Message
                    + (LastError.Line > 0
                        ? "（" + System.IO.Path.GetFileName(LastError.FilePath) + ":" + LastError.Line + "）"
                        : string.Empty);
            }
            LastError = null;
            return last;
        }

        /// <summary>把一次求值异常整理成带位置的结构化错误。</summary>
        private LispRuntimeIssue BuildRuntimeIssue(Exception ex, string fallbackFile)
        {
            var issue = new LispRuntimeIssue();
            issue.Message = ex == null ? "未知错误" : ex.Message;
            issue.FilePath = !string.IsNullOrEmpty(_evalFile) ? _evalFile : (fallbackFile ?? string.Empty);
            issue.Line = _evalLine > 0 ? _evalLine : _currentLine;
            issue.Column = _evalColumn > 0 ? _evalColumn : 1;
            issue.Code = ex is LispRuntimeError ? "LISP-RUNTIME" : "LISP-HOST";
            if (_stack.Count > 0)
            {
                issue.Function = _stack[_stack.Count - 1].FunctionName ?? string.Empty;
            }
            else if (_errorStack.Count > 0)
            {
                issue.Function = _errorStack[0];
            }
            var sb = new System.Text.StringBuilder();
            // 优先用"出错那一刻"的快照（catch 时 _stack 已被 finally 弹空）
            List<string> frames = _errorStack.Count > 0 ? _errorStack : new List<string>();
            if (frames.Count == 0)
            {
                for (int i = _stack.Count - 1; i >= 0; i--)
                {
                    LispFrame frame = _stack[i];
                    frames.Add((frame.FunctionName ?? "(匿名)")
                        + "   " + System.IO.Path.GetFileName(frame.FilePath ?? string.Empty)
                        + ":" + frame.Line);
                }
            }
            foreach (string frameText in frames)
            {
                sb.AppendLine(frameText);
            }
            issue.Stack = sb.ToString().TrimEnd();
            return issue;
        }

        /// <summary>记录当前调用栈（最内层在前），供异常报告使用。</summary>
        private void CaptureStackSnapshot()
        {
            _errorStack.Clear();
            for (int i = _stack.Count - 1; i >= 0; i--)
            {
                LispFrame frame = _stack[i];
                _errorStack.Add((frame.FunctionName ?? "(匿名)")
                    + "   " + System.IO.Path.GetFileName(frame.FilePath ?? string.Empty)
                    + ":" + frame.Line);
            }
        }

        private sealed class LispStopException : Exception { }

        private Env _globalEnv = new Env(null);
        private Env _stackEnv;

        private void CheckPause(int line)
        {
            CheckPause(line, 0, _currentFile);
        }

        /// <summary>
        /// 到一条可停的语句：先看断点（文件 + 行），再看步进（按栈深判断该不该停）。
        /// depth 是调用栈深度（0 = 顶层表单），步进的三种语义全靠它区分。
        /// </summary>
        private void CheckPause(int line, int depth, string file)
        {
            if (!_sessionActive)
            {
                return;
            }
            string path = string.IsNullOrEmpty(file) ? _sessionFile : file;
            string key = BreakKey(path, line);
            _currentFile = path;
            _currentLine = line;

            bool isBreak = _breakPoints.Contains(key);
            bool hit = isBreak;
            string cond = null;
            if (hit && _breakConditions.TryGetValue(key, out cond) && !string.IsNullOrEmpty(cond))
            {
                // 条件求值：真才暂停
                bool trueValue;
                try
                {
                    object v = Eval(ParseOne(cond), _stackEnv ?? _globalEnv, path, line, null, 0);
                    trueValue = IsTrue(v);
                }
                catch (Exception)
                {
                    trueValue = true; // 条件出错按命中处理，避免死循环
                }
                hit = trueValue;
            }
            if (hit && _logBreakPoints.Contains(key))
            {
                // 日志断点：只记录不暂停
                hit = false;
            }

            // 步进判定：步入 = 任意深度都停；步过 = 当前层或更浅；步出 = 更浅
            bool stepDue = false;
            switch (_stepMode)
            {
                case LispStepKind.In:
                    stepDue = true;
                    break;
                case LispStepKind.Over:
                    stepDue = depth <= _stepDepth;
                    break;
                case LispStepKind.Out:
                    stepDue = depth < _stepDepth;
                    break;
            }

            if (hit || _pauseRequested || stepDue)
            {
                LispStepKind firedKind = stepDue ? _stepMode : LispStepKind.None;
                _pauseRequested = false;
                _stepMode = LispStepKind.None;
                _lastPauseDepth = depth;

                // 命中计数
                if (isBreak)
                {
                    int c;
                    _breakHits.TryGetValue(key, out c);
                    _breakHits[key] = c + 1;
                }

                CaptureLocals(_stackEnv ?? _globalEnv);

                LispBreakEventArgs args = new LispBreakEventArgs(
                    path, line, ToLispVariables(SnapshotLocals()))
                {
                    HitCount = HitCountFor(key),
                    IsStep = stepDue,
                    StepKind = firedKind,
                    Depth = depth,
                    History = new List<LispTraceRecord>()
                };
                if (PauseHandler != null)
                {
                    try
                    {
                        PauseHandler(args);
                    }
                    catch (Exception)
                    {
                        // 宿主弹窗失败时按继续处理，避免调试会话无法结束。
                    }
                }

                if (args.Action == LispBreakAction.Stop)
                {
                    _stopped = true;
                    throw new LispStopException();
                }
                // 宿主回填"下一步怎么走"：StepKind 优先，老字段 ContinueWithStep 视为步过。
                LispStepKind next = args.StepKind;
                if (next == LispStepKind.None && args.ContinueWithStep)
                {
                    next = LispStepKind.Over;
                }
                _stepMode = next;
                _stepDepth = depth;
            }
        }

        private int HitCountFor(string key)
        {
            int c;
            return _breakHits.TryGetValue(key, out c) ? c : 0;
        }

        private List<LispLocalVar> SnapshotLocals()
        {
            List<LispLocalVar> list = new List<LispLocalVar>();
            Env env = _stackEnv ?? _globalEnv;
            if (env != null)
            {
                for (Env e = env; e != null; e = e.Parent)
                {
                    foreach (KeyValuePair<string, object> kv in e.Vars)
                    {
                        list.Add(new LispLocalVar { Name = kv.Key, Value = ToDisplay(kv.Value) });
                    }
                }
            }
            _lastPauseLocals = list;
            return list;
        }

        private static List<LispVariable> ToLispVariables(List<LispLocalVar> locals)
        {
            List<LispVariable> list = new List<LispVariable>();
            if (locals != null)
            {
                for (int i = 0; i < locals.Count; i++)
                {
                    list.Add(new LispVariable(locals[i].Name, locals[i].Value));
                }
            }
            return list;
        }

        private void CaptureLocals(Env env)
        {
            LispFrame frame = new LispFrame
            {
                FilePath = _currentFile,
                Line = _currentLine,
                FunctionName = _currentFunction,
                Locals = SnapshotLocals()
            };
            if (_stack.Count == 0 || _stack[_stack.Count - 1].Line != _currentLine)
            {
                _stack.Add(frame);
            }
            else
            {
                _stack[_stack.Count - 1] = frame;
            }
        }

        private string _currentFunction = string.Empty;

        // ------------------------------------------------------------------
        // 解析：文本 -> List<object> 树
        // ------------------------------------------------------------------

        private static List<object> ParseAll(string text)
        {
            List<object> forms = new List<object>();
            string t = (text ?? string.Empty);
            int pos = 0;
            SkipWs(t, ref pos);
            while (pos < t.Length)
            {
                object node = ReadNode(t, ref pos);
                if (node != null)
                {
                    forms.Add(node);
                }
                SkipWs(t, ref pos);
                if (pos < t.Length && t[pos] == ')')
                {
                    // 多余右括号：跳过，不报错
                    pos++;
                    continue;
                }
            }
            return forms;
        }

        private static object ParseOne(string expression)
        {
            int pos = 0;
            SkipWs(expression, ref pos);
            return ReadNode(expression, ref pos);
        }

        /// <summary>把字符偏移换成 1-based 行/列；只用于解析时记录节点位置。</summary>
        private static void GetPosition(string text, int pos, out int line, out int column)
        {
            line = 1;
            column = 1;
            if (string.IsNullOrEmpty(text)) return;
            if (pos > text.Length) pos = text.Length;
            for (int i = 0; i < pos; i++)
            {
                if (text[i] == '\n')
                {
                    line++;
                    column = 1;
                }
                else
                {
                    column++;
                }
            }
        }

        private static void SkipWs(string s, ref int pos)        {
            while (pos < s.Length)
            {
                char c = s[pos];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                {
                    pos++;
                    continue;
                }
                if (c == ';')
                {
                    while (pos < s.Length && s[pos] != '\n')
                    {
                        pos++;
                    }
                    continue;
                }
                break;
            }
        }

        private static object ReadNode(string s, ref int pos)
        {
            SkipWs(s, ref pos);
            if (pos >= s.Length)
            {
                return null;
            }
            char c = s[pos];
            if (c == '(')
            {
                int start = pos;
                pos++;
                int lineNo, columnNo;
                GetPosition(s, start, out lineNo, out columnNo);
                LispList list = new LispList { Line = lineNo, Column = columnNo };
                SkipWs(s, ref pos);
                while (pos < s.Length && s[pos] != ')')
                {
                    object item = ReadNode(s, ref pos);
                    if (item != null)
                    {
                        list.Add(item);
                    }
                    SkipWs(s, ref pos);
                }
                if (pos < s.Length)
                {
                    pos++; // ')'
                }
                return list;
            }
            if (c == ')')
            {
                pos++;
                return null;
            }
            if (c == '\'')
            {
                int start = pos;
                pos++;
                object quoted = ReadNode(s, ref pos);
                int lineNo, columnNo;
                GetPosition(s, start, out lineNo, out columnNo);
                LispList quoteList = new LispList { Line = lineNo, Column = columnNo };
                quoteList.Add("quote");
                quoteList.Add(quoted);
                return quoteList;
            }
            if (c == '"')
            {
                StringBuilder sb = new StringBuilder();
                pos++;
                while (pos < s.Length && s[pos] != '"')
                {
                    if (s[pos] == '\\' && pos + 1 < s.Length)
                    {
                        char next = s[pos + 1];
                        if (next == 'n') { sb.Append('\n'); }
                        else if (next == 't') { sb.Append('\t'); }
                        else if (next == '"') { sb.Append('"'); }
                        else if (next == '\\') { sb.Append('\\'); }
                        else { sb.Append(next); }
                        pos += 2;
                        continue;
                    }
                    sb.Append(s[pos]);
                    pos++;
                }
                if (pos < s.Length)
                {
                    pos++; // '"'
                }
                return new LispStringValue(sb.ToString());
            }
            // 原子：数字 / 符号
            StringBuilder token = new StringBuilder();
            while (pos < s.Length)
            {
                char ch = s[pos];
                if (ch == '(' || ch == ')' || ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n' || ch == '"')
                {
                    break;
                }
                token.Append(ch);
                pos++;
            }
            string raw = token.ToString().Trim();
            if (raw.Length == 0)
            {
                return null;
            }
            double num;
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out num))
            {
                return num;
            }
            return raw; // 符号或字符串值
        }

        // ------------------------------------------------------------------
        // 求值
        // ------------------------------------------------------------------

        private object Eval(object node, Env env, string file, int line, Env callerEnv, int depth)
        {
            // 列表节点自带源码位置：嵌套表达式出错时用最内层列表的行/列，
            // 而不是整个 defun 的起始行。
            LispList located = node as LispList;
            if (located != null)
            {
                if (located.Line > 0) line = located.Line;
                if (located.Column > 0) _evalColumn = located.Column;
            }
            // 记录"真正在求值的位置"：异常一抛出来，这里就是出错点。
            if (!string.IsNullOrEmpty(file))
            {
                _evalFile = file;
            }
            if (line > 0)
            {
                _evalLine = line;
            }
            if (node is List<object>)
            {
                return EvalList((List<object>)node, env, file, line, depth);
            }
            if (node is double || node is bool)
            {
                return node;
            }
            LispStringValue literal = node as LispStringValue;
            if (literal != null)
            {
                return literal.Value; // 字符串字面量自求值
            }
            string symbol = node as string;
            if (symbol != null)
            {
                object value = env.Get(symbol);
                if (value != null)
                {
                    return value;
                }
                // nil / T 特殊
                if (string.Equals(symbol, "nil", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                if (string.Equals(symbol, "t", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                // 未绑定符号：CAD 命令函数特殊处理
                if (IsUnsupportedCommand(symbol))
                {
                    if (TolerantMode)
                    {
                        return SkipUnsupported(symbol);
                    }
                    throw new LispRuntimeError("调试器不支持的命令函数: " + symbol);
                }
                return null; // 未定义符号按 nil
            }
            return node;
        }

        private static readonly HashSet<string> UnsupportedCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "command", "command-s", "getpoint", "getreal", "getint", "getstring", "getvar", "setvar",
            "ssget", "ssname", "sslength", "ssadd", "ssdel", "entget", "entmake", "entmod", "entdel",
            "entlast", "entnext", "entsel", "nentselp", "vla-get", "vla-put", "vlax-get-property",
            "vlax-put-property", "vlax-invoke", "vlax-invoke-method", "vl-load-com", "acet-*",
            "princ", "prin1", "print", "terpri", "prompt", "initget", "redraw", "regenerate",
            "zoom", "pan", "regen", "graphscr", "textscr", "menucmd", "startapp", "findfile",
            "vl-file-*", "vl-directory-*", "vl-catch-all-*", "getfiled", "open", "close", "read-line",
            "write-line", "read", "vlisp-compile", "vl-prin1-to-string"
        };

        private static bool IsUnsupportedCommand(string symbol)
        {
            string lower = symbol.ToLowerInvariant();
            foreach (string u in UnsupportedCommands)
            {
                if (lower == u)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>纯 LISP 内置函数名（求值时直接用名字，不查环境，避免被 nil 覆盖）。</summary>
        private static readonly HashSet<string> BuiltinNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "+", "-", "*", "/", "1+", "1-", "abs", "min", "max", "atoi", "atof", "itoa", "fix", "float",
            "=", "/=", "<", ">", "<=", ">=", "eq", "equal", "and", "or", "not", "null", "atom", "listp",
            "numberp", "stringp", "list", "car", "cdr", "cons", "append", "reverse", "nth", "length",
            "last", "assoc", "member", "subst", "mapcar", "strcat", "strlen", "substr", "strcase"
        };

        private sealed class LispRuntimeError : Exception
        {
            public LispRuntimeError(string message) : base(message) { }
        }

        private object EvalList(List<object> list, Env env, string file, int line, int depth)
        {
            if (list.Count == 0)
            {
                return null;
            }
            string head = list[0] as string;
            if (head != null)
            {
                switch (head.ToLowerInvariant())
                {
                    case "quote": return list.Count > 1 ? list[1] : null;
                    case "function": return list.Count > 1 ? list[1] : null;
                    case "progn":
                    {
                        object last = null;
                        for (int i = 1; i < list.Count; i++)
                        {
                            last = Eval(list[i], env, file, line, env, depth + 1);
                        }
                        return last;
                    }
                    case "setq":
                    {
                        object value = null;
                        for (int i = 1; i + 1 < list.Count; i += 2)
                        {
                            string name = list[i] as string;
                            if (name == null)
                            {
                                continue;
                            }
                            value = Eval(list[i + 1], env, file, line, env, depth + 1);
                            env.Set(name, value);
                        }
                        return value;
                    }
                    case "if":
                    {
                        if (list.Count < 2)
                        {
                            return null;
                        }
                        bool cond = IsTrue(Eval(list[1], env, file, line, env, depth + 1));
                        if (cond)
                        {
                            return list.Count > 2 ? Eval(list[2], env, file, line, env, depth + 1) : null;
                        }
                        return list.Count > 3 ? Eval(list[3], env, file, line, env, depth + 1) : null;
                    }
                    case "cond":
                    {
                        for (int i = 1; i < list.Count; i++)
                        {
                            List<object> clause = list[i] as List<object>;
                            if (clause == null || clause.Count == 0)
                            {
                                continue;
                            }
                            bool test = IsTrue(Eval(clause[0], env, file, line, env, depth + 1));
                            if (test)
                            {
                                object last = null;
                                for (int j = 1; j < clause.Count; j++)
                                {
                                    last = Eval(clause[j], env, file, line, env, depth + 1);
                                }
                                return last;
                            }
                        }
                        return null;
                    }
                    case "while":
                    {
                        if (list.Count < 2)
                        {
                            return null;
                        }
                        object last = null;
                        int guard = 0;
                        while (IsTrue(Eval(list[1], env, file, line, env, depth + 1)))
                        {
                            if (++guard > 1000000)
                            {
                                throw new LispRuntimeError("循环超过上限（1,000,000 次）");
                            }
                            if (_stopped)
                            {
                                break;
                            }
                            for (int i = 2; i < list.Count; i++)
                            {
                                last = Eval(list[i], env, file, line, env, depth + 1);
                            }
                        }
                        return last;
                    }
                    case "repeat":
                    {
                        if (list.Count < 3)
                        {
                            return null;
                        }
                        object countObj = Eval(list[1], env, file, line, env, depth + 1);
                        double count = ToNumber(countObj);
                        object last = null;
                        for (int i = 0; i < count; i++)
                        {
                            for (int j = 2; j < list.Count; j++)
                            {
                                last = Eval(list[j], env, file, line, env, depth + 1);
                            }
                        }
                        return last;
                    }
                    case "foreach":
                    {
                        if (list.Count < 3)
                        {
                            return null;
                        }
                        string varName = list[1] as string;
                        object coll = Eval(list[2], env, file, line, env, depth + 1);
                        List<object> items = ToList(coll);
                        object last = null;
                        for (int i = 0; i < items.Count; i++)
                        {
                            if (varName != null)
                            {
                                env.Set(varName, items[i]);
                            }
                            for (int j = 3; j < list.Count; j++)
                            {
                                last = Eval(list[j], env, file, line, env, depth + 1);
                            }
                        }
                        return last;
                    }
                    case "defun":
                    {
                        if (list.Count < 3)
                        {
                            return null;
                        }
                        string fname = list[1] as string;
                        if (fname == null)
                        {
                            return null;
                        }
                        UserFunction fn = BuildUserFunction(list);
                        fn.FilePath = file;
                        fn.Line = line;
                        env.Set(fname, fn);
                        return fname;
                    }
                    case "lambda":
                    {
                        UserFunction fn = BuildUserFunction(list);
                        fn.Name = "lambda";
                        return fn;
                    }
                    case "set":
                    {
                        if (list.Count >= 3)
                        {
                            string name = Eval(list[1], env, file, line, env, depth + 1) as string;
                            if (name != null)
                            {
                                env.Set(name, Eval(list[2], env, file, line, env, depth + 1));
                            }
                        }
                        return null;
                    }
                    case "apply":
                    {
                        if (list.Count >= 3)
                        {
                            object fn = Eval(list[1], env, file, line, env, depth + 1);
                            object argList = Eval(list[2], env, file, line, env, depth + 1);
                            return Apply(fn, ToList(argList), env, file, line, depth);
                        }
                        return null;
                    }
                }
            }

            // 普通函数调用：内置函数名直接使用，其余求值函数与参数
            object func;
            string headSymbol = list[0] as string;
            if (headSymbol != null && BuiltinNames.Contains(headSymbol))
            {
                func = headSymbol;
            }
            else
            {
                func = Eval(list[0], env, file, line, env, depth);
            }
            List<object> args = new List<object>();
            for (int i = 1; i < list.Count; i++)
            {
                args.Add(Eval(list[i], env, file, line, env, depth + 1));
            }
            return Apply(func, args, env, file, line, depth);
        }

        private UserFunction BuildUserFunction(List<object> list)
        {
            UserFunction fn = new UserFunction();
            string fname = list[1] as string;
            fn.Name = fname ?? "lambda";
            List<object> paramList = list[2] as List<object>;
            if (paramList != null)
            {
                bool afterSlash = false;
                for (int i = 0; i < paramList.Count; i++)
                {
                    string p = paramList[i] as string;
                    if (p == null)
                    {
                        continue;
                    }
                    if (p == "/")
                    {
                        afterSlash = true;
                        continue;
                    }
                    if (afterSlash)
                    {
                        fn.Locals.Add(p);
                    }
                    else
                    {
                        fn.Params.Add(p);
                    }
                }
            }
            int bodyStart = list.Count > 3 ? 3 : list.Count;
            for (int i = bodyStart; i < list.Count; i++)
            {
                fn.Body.Add(ToRawText(list[i]));
                fn.BodyNodes.Add(list[i]);
            }
            return fn;
        }

        /// <summary>把解析节点还原为可重新求值的文本（用于函数体延迟求值）。</summary>
        private static string ToRawText(object node)
        {
            if (node is List<object>)
            {
                List<object> list = (List<object>)node;
                StringBuilder sb = new StringBuilder();
                sb.Append('(');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(' ');
                    }
                    sb.Append(ToRawText(list[i]));
                }
                sb.Append(')');
                return sb.ToString();
            }
            if (node is LispStringValue)
            {
                string s = ((LispStringValue)node).Value;
                return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            }
            if (node is string)
            {
                return (string)node; // 符号原样
            }
            if (node is double)
            {
                return ((double)node).ToString(CultureInfo.InvariantCulture);
            }
            if (node is bool)
            {
                return ((bool)node) ? "T" : "nil";
            }
            return "nil";
        }

        private object Apply(object func, List<object> args, Env env, string file, int line, int depth)
        {
            if (func is UserFunction)
            {
                UserFunction fn = (UserFunction)func;
                Env callEnv = new Env(env);
                int paramIndex = 0;
                for (int i = 0; i < fn.Params.Count; i++)
                {
                    object v = paramIndex < args.Count ? args[paramIndex++] : null;
                    callEnv.Define(fn.Params[i], v);
                }
                for (int i = 0; i < fn.Locals.Count; i++)
                {
                    callEnv.Define(fn.Locals[i], null);
                }

                string prevFunction = _currentFunction;
                _currentFunction = fn.Name;
                if (_sessionActive && _stack.Count < 200)
                {
                    _stack.Add(new LispFrame
                    {
                        FilePath = file,
                        Line = line,
                        FunctionName = fn.Name,
                        Locals = SnapshotCallLocals(callEnv)
                    });
                    // 现场快照：异常会让 finally 逐个弹栈，等到 catch 时栈已经空了，
                    // 所以"进到哪一层"就在哪一层留一份，错误报告直接用它。
                    CaptureStackSnapshot();
                }
                Env prevStackEnv = _stackEnv;
                _stackEnv = callEnv;

                object result = null;
                try
                {
                    // 步入/步出靠这个停点：进入被调函数体时按栈深判断要不要停。
                    // 步过（Over）在当前层之上停，这里 depth 更深，所以不会停 —— 三者由此真正分开。
                    if (_sessionActive && _stepMode != LispStepKind.None)
                    {
                        CheckPause(fn.Line, _stack.Count, fn.FilePath);
                    }
                    for (int i = 0; i < fn.Body.Count; i++)
                    {
                        object bodyNode = i < fn.BodyNodes.Count ? fn.BodyNodes[i] : ParseOne(fn.Body[i]);
                        result = Eval(bodyNode, callEnv, fn.FilePath, fn.Line, callEnv, depth + 1);
                    }
                }
                finally
                {
                    if (_stack.Count > 0)
                    {
                        _stack.RemoveAt(_stack.Count - 1);
                    }
                    _stackEnv = prevStackEnv;
                    _currentFunction = prevFunction;
                }
                return result;
            }

            if (func is string)
            {
                return ApplyBuiltin((string)func, args, env, file, line);
            }
            return null;
        }

        private List<LispLocalVar> SnapshotCallLocals(Env env)
        {
            List<LispLocalVar> list = new List<LispLocalVar>();
            for (Env e = env; e != null; e = e.Parent)
            {
                foreach (KeyValuePair<string, object> kv in e.Vars)
                {
                    list.Add(new LispLocalVar { Name = kv.Key, Value = ToDisplay(kv.Value) });
                }
            }
            return list;
        }

        private object ApplyBuiltin(string name, List<object> args, Env env, string file, int line)
        {
            string n = name.ToLowerInvariant();
            switch (n)
            {
                // 算术
                case "+":
                {
                    double sum = 0;
                    for (int i = 0; i < args.Count; i++) { sum += ToNumber(args[i]); }
                    return sum;
                }
                case "-":
                {
                    if (args.Count == 0) { return 0; }
                    double v = ToNumber(args[0]);
                    if (args.Count == 1) { return -v; }
                    for (int i = 1; i < args.Count; i++) { v -= ToNumber(args[i]); }
                    return v;
                }
                case "*":
                {
                    double p = 1;
                    for (int i = 0; i < args.Count; i++) { p *= ToNumber(args[i]); }
                    return p;
                }
                case "/":
                {
                    if (args.Count == 0) { return 0; }
                    double v = ToNumber(args[0]);
                    for (int i = 1; i < args.Count; i++)
                    {
                        double d = ToNumber(args[i]);
                        if (d == 0) { throw new LispRuntimeError("除数为 0"); }
                        v /= d;
                    }
                    return v;
                }
                case "1+": return args.Count > 0 ? ToNumber(args[0]) + 1 : 1;
                case "1-": return args.Count > 0 ? ToNumber(args[0]) - 1 : -1;
                case "abs": return args.Count > 0 ? Math.Abs(ToNumber(args[0])) : 0;
                case "min":
                {
                    if (args.Count == 0) { return null; }
                    double m = ToNumber(args[0]);
                    for (int i = 1; i < args.Count; i++) { m = Math.Min(m, ToNumber(args[i])); }
                    return m;
                }
                case "max":
                {
                    if (args.Count == 0) { return null; }
                    double m = ToNumber(args[0]);
                    for (int i = 1; i < args.Count; i++) { m = Math.Max(m, ToNumber(args[i])); }
                    return m;
                }
                case "atoi": return args.Count > 0 ? Math.Floor(ToNumber(args[0])) : 0;
                case "atof": return args.Count > 0 ? ToNumber(args[0]) : 0;
                case "itoa": return args.Count > 0 ? ToDisplay(args[0]) : "0";
                case "fix": return args.Count > 0 ? Math.Truncate(ToNumber(args[0])) : 0;
                case "float": return args.Count > 0 ? ToNumber(args[0]) : 0;

                // 比较
                case "=":
                {
                    if (args.Count < 2) { return true; }
                    object first = args[0];
                    for (int i = 1; i < args.Count; i++)
                    {
                        if (!ValueEquals(first, args[i])) { return null; }
                    }
                    return true;
                }
                case "/=":
                {
                    if (args.Count < 2) { return null; }
                    for (int i = 0; i < args.Count; i++)
                    {
                        for (int j = i + 1; j < args.Count; j++)
                        {
                            if (ValueEquals(args[i], args[j])) { return null; }
                        }
                    }
                    return true;
                }
                case "<":
                    return args.Count >= 2 && ToNumber(args[0]) < ToNumber(args[1]) ? true : (object)null;
                case ">":
                    return args.Count >= 2 && ToNumber(args[0]) > ToNumber(args[1]) ? true : (object)null;
                case "<=":
                    return args.Count >= 2 && ToNumber(args[0]) <= ToNumber(args[1]) ? true : (object)null;
                case ">=":
                    return args.Count >= 2 && ToNumber(args[0]) >= ToNumber(args[1]) ? true : (object)null;
                case "eq":
                    return args.Count >= 2 && ReferenceEquals(args[0], args[1]) ? true : (object)null;
                case "equal":
                {
                    if (args.Count < 2) { return null; }
                    object a = args[0], b = args[1];
                    if (a is List<object> || b is List<object> || a is string || b is string)
                    {
                        return ValueEquals(a, b) ? true : (object)null;
                    }
                    return ReferenceEquals(a, b) ? true : (object)null;
                }

                // 逻辑
                case "and":
                {
                    object last = true;
                    for (int i = 0; i < args.Count; i++)
                    {
                        last = args[i];
                        if (!IsTrue(last)) { return null; }
                    }
                    return last;
                }
                case "or":
                {
                    object last = null;
                    for (int i = 0; i < args.Count; i++)
                    {
                        last = args[i];
                        if (IsTrue(last)) { return last; }
                    }
                    return last;
                }
                case "not": return args.Count > 0 && !IsTrue(args[0]) ? true : (object)null;
                case "null": return args.Count > 0 && IsNil(args[0]) ? true : (object)null;
                case "atom": return args.Count > 0 && !(args[0] is List<object>) ? true : (object)null;
                case "listp": return args.Count > 0 && args[0] is List<object> ? true : (object)null;
                case "numberp": return args.Count > 0 && args[0] is double ? true : (object)null;
                case "stringp": return args.Count > 0 && args[0] is string ? true : (object)null;

                // 列表
                case "list": return new List<object>(args);
                case "car":
                    return args.Count > 0 && args[0] is List<object> && ((List<object>)args[0]).Count > 0
                        ? ((List<object>)args[0])[0] : (object)null;
                case "cdr":
                {
                    if (args.Count > 0 && args[0] is List<object>)
                    {
                        List<object> src = (List<object>)args[0];
                        if (src.Count <= 1) { return null; }
                        List<object> copy = new List<object>(src.GetRange(1, src.Count - 1));
                        return copy;
                    }
                    return null;
                }
                case "cons":
                {
                    List<object> list = args.Count > 1 && args[1] is List<object>
                        ? new List<object>((List<object>)args[1]) : new List<object>();
                    list.Insert(0, args.Count > 0 ? args[0] : null);
                    return list;
                }
                case "append":
                {
                    List<object> result = new List<object>();
                    for (int i = 0; i < args.Count; i++)
                    {
                        List<object> part = ToList(args[i]);
                        result.AddRange(part);
                    }
                    return result;
                }
                case "reverse":
                {
                    List<object> list = args.Count > 0 ? ToList(args[0]) : new List<object>();
                    list.Reverse();
                    return list;
                }
                case "nth":
                {
                    if (args.Count < 2) { return null; }
                    int idx = (int)ToNumber(args[0]);
                    List<object> list = ToList(args[1]);
                    return idx >= 0 && idx < list.Count ? list[idx] : (object)null;
                }
                case "length":
                    return args.Count > 0 ? (double)ToList(args[0]).Count : 0;
                case "last":
                    return args.Count > 0 && ToList(args[0]).Count > 0
                        ? ToList(args[0])[ToList(args[0]).Count - 1] : (object)null;
                case "assoc":
                {
                    if (args.Count < 2) { return null; }
                    object key = args[0];
                    List<object> alist = ToList(args[1]);
                    for (int i = 0; i < alist.Count; i++)
                    {
                        List<object> pair = alist[i] as List<object>;
                        if (pair != null && pair.Count > 0 && ValueEquals(pair[0], key))
                        {
                            return pair;
                        }
                    }
                    return null;
                }
                case "member":
                {
                    if (args.Count < 2) { return null; }
                    object key = args[0];
                    List<object> list = ToList(args[1]);
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (ValueEquals(list[i], key))
                        {
                            return list.GetRange(i, list.Count - i);
                        }
                    }
                    return null;
                }
                case "subst":
                {
                    if (args.Count < 3) { return null; }
                    return Subst(args[0], args[1], args[2]);
                }
                case "mapcar":
                {
                    if (args.Count < 2) { return null; }
                    object fnObj = args[0];
                    List<object> firstList = ToList(args[1]);
                    List<object> result = new List<object>();
                    for (int i = 0; i < firstList.Count; i++)
                    {
                        List<object> callArgs = new List<object>();
                        callArgs.Add(firstList[i]);
                        for (int a = 2; a < args.Count; a++)
                        {
                            List<object> other = ToList(args[a]);
                            callArgs.Add(i < other.Count ? other[i] : null);
                        }
                        result.Add(Apply(fnObj, callArgs, env, file, line, 0));
                    }
                    return result;
                }

                // 字符串
                case "strcat":
                {
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < args.Count; i++)
                    {
                        sb.Append(ToStringValue(args[i]));
                    }
                    return sb.ToString();
                }
                case "strlen":
                    return args.Count > 0 ? (double)ToStringValue(args[0]).Length : 0;
                case "substr":
                {
                    if (args.Count < 2)
                    {
                        return string.Empty;
                    }
                    string s = ToStringValue(args[0]);
                    int start = (int)ToNumber(args[1]);
                    int len = args.Count > 2 ? (int)ToNumber(args[2]) : s.Length;
                    if (start < 1) { start = 1; }
                    int from = Math.Min(start - 1, s.Length);
                    int count = Math.Min(len, s.Length - from);
                    return count > 0 ? s.Substring(from, count) : string.Empty;
                }
                case "strcase":
                {
                    if (args.Count == 0)
                    {
                        return string.Empty;
                    }
                    string s = ToStringValue(args[0]);
                    bool upper = args.Count > 1 ? IsTrue(args[1]) : true;
                    return upper ? s.ToUpperInvariant() : s.ToLowerInvariant();
                }
                case "strcat-fp":
                    return args.Count > 0 ? ToStringValue(args[0]) : string.Empty;

                default:
                    if (IsUnsupportedCommand(name))
                    {
                        if (TolerantMode)
                        {
                            return SkipUnsupported(name);
                        }
                        throw new LispRuntimeError("调试器不支持的命令函数: " + name);
                    }
                    if (TolerantMode)
                    {
                        // 可能是后面文件里才定义的函数，工程级加载时先按 nil 放行
                        return SkipUnsupported(name);
                    }
                    throw new LispRuntimeError("未定义的函数: " + name);
            }
        }

        private object Subst(object newItem, object oldItem, object target)
        {
            if (target is List<object>)
            {
                List<object> list = (List<object>)target;
                List<object> result = new List<object>();
                for (int i = 0; i < list.Count; i++)
                {
                    result.Add(ValueEquals(list[i], oldItem) ? newItem : Subst(newItem, oldItem, list[i]));
                }
                return result;
            }
            return ValueEquals(target, oldItem) ? newItem : target;
        }

        // ------------------------------------------------------------------
        // 工具
        // ------------------------------------------------------------------

        private static bool IsNil(object v) { return v == null || (v is bool && !((bool)v)) || v is double && ((double)v) == 0; }
        private static bool IsTrue(object v)
        {
            if (v == null) { return false; }
            if (v is bool) { return (bool)v; }
            if (v is double) { return (double)v != 0; }
            if (v is string) { return ((string)v).Length > 0; }
            if (v is List<object>) { return ((List<object>)v).Count > 0; }
            return true;
        }

        /// <summary>取字符串值（字符串字面量/符号值/数字等按 AutoLISP 字符串语义）。</summary>
        private static string ToStringValue(object v)
        {
            if (v is string) { return (string)v; }
            if (v is LispStringValue) { return ((LispStringValue)v).Value; }
            if (v == null) { return string.Empty; }
            if (v is double)
            {
                double d = (double)v;
                if (d == Math.Floor(d) && Math.Abs(d) < 1e15)
                {
                    return ((long)d).ToString(CultureInfo.InvariantCulture);
                }
                return d.ToString(CultureInfo.InvariantCulture);
            }
            if (v is bool) { return ((bool)v) ? "T" : string.Empty; }
            if (v is List<object>) { return ToDisplay(v); }
            return v.ToString();
        }

        private static double ToNumber(object v)
        {
            if (v is LispStringValue) { v = ((LispStringValue)v).Value; }
            if (v == null) { return 0; }
            if (v is double) { return (double)v; }
            if (v is bool) { return (bool)v ? 1 : 0; }
            if (v is string)
            {
                double d;
                return double.TryParse((string)v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0;
            }
            return 0;
        }

        private static List<object> ToList(object v)
        {
            return v as List<object> ?? new List<object>();
        }

        private static bool ValueEquals(object a, object b)
        {
            if (a is double || b is double)
            {
                return ToNumber(a) == ToNumber(b);
            }
            if (a == null && b == null) { return true; }
            if (a == null || b == null) { return false; }
            if (a is List<object> || b is List<object>)
            {
                List<object> la = ToList(a);
                List<object> lb = ToList(b);
                if (la.Count != lb.Count) { return false; }
                for (int i = 0; i < la.Count; i++)
                {
                    if (!ValueEquals(la[i], lb[i])) { return false; }
                }
                return true;
            }
            if (a is bool || b is bool)
            {
                return IsTrue(a) == IsTrue(b);
            }
            if (a is string || b is string)
            {
                return string.Equals(ToDisplay(a), ToDisplay(b), StringComparison.Ordinal);
            }
            return object.Equals(a, b);
        }

        private static string ToDisplay(object v)
        {
            if (v == null) { return "nil"; }
            if (v is bool) { return (bool)v ? "T" : "nil"; }
            if (v is double)
            {
                double d = (double)v;
                if (d == Math.Floor(d) && Math.Abs(d) < 1e15)
                {
                    return ((long)d).ToString(CultureInfo.InvariantCulture);
                }
                return d.ToString(CultureInfo.InvariantCulture);
            }
            if (v is string)
            {
                // 求值后的字符串值加引号显示
                return "\"" + ((string)v) + "\"";
            }
            if (v is LispStringValue)
            {
                return "\"" + ((LispStringValue)v).Value + "\"";
            }
            if (v is List<object>)
            {
                List<object> list = (List<object>)v;
                StringBuilder sb = new StringBuilder();
                sb.Append('(');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) { sb.Append(' '); }
                    sb.Append(ToDisplay(list[i]));
                }
                sb.Append(')');
                return sb.ToString();
            }
            if (v is UserFunction)
            {
                return "#<函数 " + ((UserFunction)v).Name + ">";
            }
            return v.ToString();
        }

        /// <summary>估算某个 form 在源码文本中的起始行号（第 1 行为 1）。</summary>
        /// <summary>
        /// 扫出每个顶层表单的起始偏移（跳过字符串与 ';' 注释，括号配平）。
        /// 断点行号靠它算，不能靠"首原子向前搜索"——同名符号会被算到前面的 defun 行上。
        /// </summary>
        private static List<int> TopLevelFormOffsets(string text)
        {
            var starts = new List<int>();
            if (string.IsNullOrEmpty(text))
            {
                return starts;
            }
            int depth = 0;
            bool inString = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (c == '\\')
                    {
                        i++;
                        continue;
                    }
                    if (c == '"')
                    {
                        inString = false;
                    }
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    continue;
                }
                if (c == ';')
                {
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                    }
                    continue;
                }
                if (c == '(')
                {
                    if (depth == 0)
                    {
                        starts.Add(i);
                    }
                    depth++;
                }
                else if (c == ')' && depth > 0)
                {
                    depth--;
                }
            }
            return starts;
        }

        private static int CountLines(string s)
        {
            int n = 0;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\n') { n++; }
            }
            return n;
        }
    }
}
