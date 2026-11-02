﻿using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════════
    //  13. Command Service 统一命令服务 — 参考: src/vs/platform/commands/common/commands.ts
    //  VS Code 的 ICommandService：统一命令注册/执行/事件通知，
    //  支持命令执行前/后事件、命令元数据、命令参数约束。
    // ════════════════════════════════════════════════════════════════════

    // Note: CommandMetadata is defined in AdvancedFeatures2.cs

    /// <summary>命令事件参数。</summary>
    public sealed class CommandEventArgs : EventArgs
    {
        public string CommandId { get; set; }
        public object[] Args { get; set; }
    }

    /// <summary>统一命令服务。对应 VS Code 的 CommandService。</summary>
    public sealed class CommandService
    {
        private static CommandService _instance;
        public static CommandService Instance => _instance ?? (_instance = new CommandService());

        private readonly Dictionary<string, CommandEntry> _commands =
            new Dictionary<string, CommandEntry>(StringComparer.OrdinalIgnoreCase);

        public event EventHandler<CommandEventArgs> OnWillExecuteCommand;
        public event EventHandler<CommandEventArgs> OnDidExecuteCommand;
        public event Action<string> OnDidRegisterCommand;

        private sealed class CommandEntry
        {
            public Action<object[]> Handler;
            public CommandMetadata Metadata;
        }

        /// <summary>注册命令。</summary>
        public void RegisterCommand(string id, Action<object[]> handler, CommandMetadata metadata = null)
        {
            if (string.IsNullOrEmpty(id) || handler == null) return;
            _commands[id] = new CommandEntry { Handler = handler, Metadata = metadata };
            OnDidRegisterCommand?.Invoke(id);
        }

        /// <summary>注册简单命令（无参数）。</summary>
        public void RegisterCommand(string id, Action handler, CommandMetadata metadata = null)
        {
            RegisterCommand(id, _ => handler(), metadata);
        }

        /// <summary>注销命令。</summary>
        public void UnregisterCommand(string id)
        {
            if (!string.IsNullOrEmpty(id))
                _commands.Remove(id);
        }

        /// <summary>执行命令。</summary>
        public bool ExecuteCommand(string id, params object[] args)
        {
            if (string.IsNullOrEmpty(id) || !_commands.TryGetValue(id, out var entry))
                return false;

            OnWillExecuteCommand?.Invoke(this, new CommandEventArgs { CommandId = id, Args = args });
            try
            {
                entry.Handler(args);
                OnDidExecuteCommand?.Invoke(this, new CommandEventArgs { CommandId = id, Args = args });
                return true;
            }
            catch (Exception ex)
            {
                NotificationService.Instance.Error("执行命令 " + id + " 失败: " + ex.Message);
                return false;
            }
        }

        /// <summary>检查命令是否已注册。</summary>
        public bool HasCommand(string id) => !string.IsNullOrEmpty(id) && _commands.ContainsKey(id);

        /// <summary>获取所有命令的 ID 和元数据。</summary>
        public IEnumerable<(string Id, CommandMetadata Meta)> GetAllCommands()
        {
            return _commands.Select(kv => (kv.Key, kv.Value.Metadata));
        }

        /// <summary>注册内置命令。</summary>
        public void RegisterBuiltinCommands(Action<string> quickOpenHandler,
            Action newFile, Action save, Action saveAll, Action openFile,
            Action build, Action buildAll, Action run, Action toggleTerminal,
            Action toggleProblems, Action openSettings, Action openKeybindings,
            Action formatDocument, Action toggleComment, Func<bool> hasEditor)
        {
            RegisterCommand("workbench.action.files.new", _ => newFile(),
                new CommandMetadata { Description = "新建文件", Category = "文件" });
            RegisterCommand("workbench.action.files.save", _ => save(),
                new CommandMetadata { Description = "保存当前文件", Category = "文件" });
            RegisterCommand("workbench.action.files.saveAll", _ => saveAll(),
                new CommandMetadata { Description = "保存所有文件", Category = "文件" });
            RegisterCommand("workbench.action.files.openFile", _ => openFile(),
                new CommandMetadata { Description = "打开文件", Category = "文件" });
            RegisterCommand("workbench.action.build", _ => build(),
                new CommandMetadata { Description = "构建", Category = "构建" });
            RegisterCommand("workbench.action.buildAll", _ => buildAll(),
                new CommandMetadata { Description = "构建全部", Category = "构建" });
            RegisterCommand("workbench.action.run", _ => run(),
                new CommandMetadata { Description = "运行", Category = "运行" });
            RegisterCommand("workbench.action.terminal.toggle", _ => toggleTerminal(),
                new CommandMetadata { Description = "切换终端", Category = "终端" });
            RegisterCommand("workbench.action.problems.toggle", _ => toggleProblems(),
                new CommandMetadata { Description = "切换问题面板", Category = "面板" });
            RegisterCommand("workbench.action.openSettings", _ => openSettings(),
                new CommandMetadata { Description = "打开设置", Category = "设置" });
            RegisterCommand("workbench.action.openKeybindings", _ => openKeybindings(),
                new CommandMetadata { Description = "打开快捷键设置", Category = "设置" });
            RegisterCommand("editor.action.formatDocument", _ => formatDocument(),
                new CommandMetadata { Description = "格式化文档", Category = "编辑器" });
            RegisterCommand("editor.action.commentLine", _ => toggleComment(),
                new CommandMetadata { Description = "注释/取消注释", Category = "编辑器" });
            RegisterCommand("workbench.action.quickOpen", _ => quickOpenHandler(""),
                new CommandMetadata { Description = "快速打开文件", Category = "导航" });
            RegisterCommand("workbench.action.showCommands", _ => quickOpenHandler(">"),
                new CommandMetadata { Description = "显示命令面板", Category = "导航" });
            RegisterCommand("editor.action.gotoLine", args =>
            {
                if (args != null && args.Length > 0 && args[0] is int line)
                    quickOpenHandler(":" + line);
            }, new CommandMetadata { Description = "跳转到行", Category = "导航" });
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  14. Notification Service Toast 通知系统 — 参考: src/vs/platform/notification/common/notification.ts
    //  VS Code 的通知系统：右下角弹出 Toast 通知，分级 Info/Warning/Error，
    //  支持自动消失、手动关闭、操作按钮。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>通知严重级别。</summary>
    public enum NotificationSeverity
    {
        Info,
        Warning,
        Error
    }

    /// <summary>通知操作按钮。</summary>
#if false // DUPLICATE NotificationAction
    public sealed class NotificationAction
    {
        public string Label { get; set; }
        public Action Callback { get; set; }
    }
#endif // NotificationAction

    /// <summary>通知条目。</summary>
#if false // DUPLICATE NotificationEntry
    public sealed class NotificationEntry
    {
        public NotificationSeverity Severity { get; set; }
        public string Message { get; set; }
        public List<NotificationAction> Actions { get; set; } = new List<NotificationAction>();
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public bool IsSticky { get; set; }
    }
#endif // NotificationEntry

    /// <summary>
    /// 通知服务。对应 VS Code 的 INotificationService。
    /// 在主窗口右下角弹出 Toast 通知。
    /// </summary>
#if false // DUPLICATE NotificationService
    public sealed class NotificationService
    {
        private static NotificationService _instance;
        public static NotificationService Instance => _instance ?? (_instance = new NotificationService());

        private readonly List<NotificationEntry> _notifications = new List<NotificationEntry>();
        private Panel _toastContainer;

        public event Action<NotificationEntry> OnNotification;

        /// <summary>设置 Toast 容器（主窗口右下角的 Panel）。</summary>
        public void SetContainer(Panel container)
        {
            _toastContainer = container;
        }

        /// <summary>显示信息通知。</summary>
        public void Info(string message, params NotificationAction[] actions)
        {
            Show(NotificationSeverity.Info, message, false, actions);
        }

        /// <summary>显示警告通知。</summary>
        public void Warn(string message, params NotificationAction[] actions)
        {
            Show(NotificationSeverity.Warning, message, false, actions);
        }

        /// <summary>显示错误通知。</summary>
        public void Error(string message, params NotificationAction[] actions)
        {
            Show(NotificationSeverity.Error, message, true, actions);
        }

        private void Show(NotificationSeverity severity, string message, bool sticky, NotificationAction[] actions)
        {
            var entry = new NotificationEntry
            {
                Severity = severity,
                Message = message,
                IsSticky = sticky
            };
            if (actions != null) entry.Actions.AddRange(actions);
            _notifications.Add(entry);
            OnNotification?.Invoke(entry);

            if (_toastContainer != null)
            {
                Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
                {
                    ShowToast(entry);
                }));
            }
        }

        private void ShowToast(NotificationEntry entry)
        {
            if (_toastContainer == null) return;

            var toast = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 4),
                MaxWidth = 400,
                HorizontalAlignment = HorizontalAlignment.Right,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 8,
                    ShadowDepth = 2,
                    Opacity = 0.3
                }
            };

            // 颜色按级别
            Color bg, border, text;
            if (entry.Severity == NotificationSeverity.Error)
            {
                bg = Color.FromArgb(240, 60, 20, 20); border = Color.FromRgb(200, 40, 40); text = Colors.White;
            }
            else if (entry.Severity == NotificationSeverity.Warning)
            {
                bg = Color.FromArgb(240, 50, 45, 15); border = Color.FromRgb(200, 160, 30); text = Colors.White;
            }
            else
            {
                bg = Color.FromArgb(240, 30, 30, 40); border = Color.FromRgb(80, 120, 200); text = Colors.White;
            }
            toast.Background = new SolidColorBrush(bg);
            toast.BorderBrush = new SolidColorBrush(border);

            var panel = new StackPanel();

            // 图标 + 消息
            string icon = entry.Severity == NotificationSeverity.Error ? "✖"
                : entry.Severity == NotificationSeverity.Warning ? "⚠"
                : "ℹ";
            var msgPanel = new StackPanel { Orientation = Orientation.Horizontal };
            var iconBlock = new TextBlock { Text = icon + "  ", FontSize = 14, Foreground = new SolidColorBrush(text) };
            var msgBlock = new TextBlock
            {
                Text = entry.Message,
                FontSize = 12,
                Foreground = new SolidColorBrush(text),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 340
            };
            msgPanel.Children.Add(iconBlock);
            msgPanel.Children.Add(msgBlock);
            panel.Children.Add(msgPanel);

            // 操作按钮
            if (entry.Actions.Count > 0)
            {
                var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
                foreach (var action in entry.Actions)
                {
                    var btn = new Button
                    {
                        Content = action.Label,
                        FontSize = 11,
                        Padding = new Thickness(8, 2, 8, 2),
                        Margin = new Thickness(0, 0, 4, 0),
                        Background = Brushes.Transparent,
                        BorderBrush = new SolidColorBrush(Color.FromArgb(100, 255, 255, 255)),
                        Foreground = new SolidColorBrush(text)
                    };
                    btn.Click += (s, e) => { action.Callback?.Invoke(); RemoveToast(toast); };
                    btnPanel.Children.Add(btn);
                }
                panel.Children.Add(btnPanel);
            }

            // 关闭按钮
            var closeBtn = new Button
            {
                Content = "✕",
                FontSize = 10,
                Width = 18,
                Height = 18,
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                Foreground = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            closeBtn.Click += (s, e) => RemoveToast(toast);
            panel.Children.Add(closeBtn);

            toast.Child = panel;
            _toastContainer.Children.Add(toast);

            // 非 sticky 通知自动消失
            if (!entry.IsSticky)
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                timer.Tick += (s, e) => { timer.Stop(); RemoveToast(toast); };
                timer.Start();
            }
        }

        private void RemoveToast(Border toast)
        {
            if (_toastContainer != null && _toastContainer.Children.Contains(toast))
            {
                var anim = new System.Windows.Media.Animation.DoubleAnimation
                {
                    From = 1,
                    To = 0,
                    Duration = TimeSpan.FromMilliseconds(200)
                };
                anim.Completed += (s, e) => _toastContainer.Children.Remove(toast);
                toast.BeginAnimation(OpacityProperty, anim);
            }
        }

        /// <summary>获取所有通知历史。</summary>
        public IReadOnlyList<NotificationEntry> AllNotifications => _notifications.AsReadOnly();
    }
#endif // NotificationService

    // ════════════════════════════════════════════════════════════════════
    //  15. Call Hierarchy 函数调用层次 — 参考: src/vs/workbench/contrib/callHierarchy/
    //  VS Code 的 Shift+F12：查看函数被谁调用 / 调用了谁，
    //  以 TreeView 形式展示调用层次。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>调用层次方向。</summary>
    public enum CallHierarchyDirection
    {
        Incoming,  // 谁调用了此函数
        Outgoing   // 此函数调用了谁
    }

    /// <summary>调用层次项。</summary>
#if false // DUPLICATE CallHierarchyItem
    public sealed class CallHierarchyItem
    {
        public string Name { get; set; }
        public string FilePath { get; set; }
        public int Line { get; set; }
        public string Kind { get; set; } // "function" | "method" | "class"
        public List<CallHierarchyItem> Children { get; set; } = new List<CallHierarchyItem>();
    }
#endif // CallHierarchyItem

    /// <summary>
    /// 调用层次窗口。对应 VS Code 的 CallHierarchyPeekWidget。
    /// </summary>
#if false // DUPLICATE CallHierarchyWindow
    public sealed class CallHierarchyWindow : Window
    {
        private readonly TreeView _tree;
        private CallHierarchyDirection _direction = CallHierarchyDirection.Incoming;
        private readonly TextDocument _document;
        private readonly string _rootFunctionName;
        private readonly string _languageId;

        public CallHierarchyWindow(TextEditor editor)
        {
            _document = editor.Document;
            _languageId = editor is CodeEditor ce ? ce.CodeLanguage?.ToLowerInvariant() : null;

            // 查找当前光标所在函数
            _rootFunctionName = FindFunctionAtCaret(editor);

            Title = "调用层次 - " + _rootFunctionName;
            Width = 600;
            Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            var root = new DockPanel();

            // 工具栏
            var toolbar = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(toolbar, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(toolbar, Dock.Top);

            var bar = new StackPanel { Orientation = Orientation.Horizontal };

            var incomingBtn = new RadioButton
            {
                Content = "入站调用（谁调用了我）",
                Margin = new Thickness(0, 0, 12, 0),
                IsChecked = true,
                FontSize = 12
            };
            incomingBtn.Checked += (s, e) => { _direction = CallHierarchyDirection.Incoming; RebuildTree(); };
            bar.Children.Add(incomingBtn);

            var outgoingBtn = new RadioButton
            {
                Content = "出站调用（我调用了谁）",
                Margin = new Thickness(0, 0, 12, 0),
                FontSize = 12
            };
            outgoingBtn.Checked += (s, e) => { _direction = CallHierarchyDirection.Outgoing; RebuildTree(); };
            bar.Children.Add(outgoingBtn);

            toolbar.Child = bar;
            root.Children.Add(toolbar);

            _tree = new TreeView { FontSize = 12 };
            IdeTheme.Bind(_tree, TreeView.BackgroundProperty, IdeTheme.BackgroundKey);
            root.Children.Add(_tree);

            Content = root;
            RebuildTree();
        }

        /// <summary>查找光标所在的函数名。</summary>
        private string FindFunctionAtCaret(TextEditor editor)
        {
            int offset = editor.TextArea.Caret.Offset;
            var text = editor.Document.Text;

            if (_languageId == "lisp")
            {
                for (int i = offset; i >= 6; i--)
                {
                    if (text[i] == '(' &&
                        i + 6 <= text.Length &&
                        string.Equals(text.Substring(i, 6), "(defun", StringComparison.OrdinalIgnoreCase))
                    {
                        int nameStart = i + 7;
                        while (nameStart < text.Length && char.IsWhiteSpace(text[nameStart])) nameStart++;
                        int nameEnd = nameStart;
                        while (nameEnd < text.Length && !char.IsWhiteSpace(text[nameEnd])) nameEnd++;
                        return text.Substring(nameStart, nameEnd - nameStart);
                    }
                }
            }
            else
            {
                // C#：查找 method/property 定义
                var regex = new Regex(@"\b(public|private|protected|internal)\s+(static\s+)?(async\s+)?\w+\s+(\w+)\s*\(");
                var matches = regex.Matches(text);
                for (int i = matches.Count - 1; i >= 0; i--)
                {
                    if (matches[i].Index <= offset)
                        return matches[i].Groups[4].Value;
                }
            }
            return "未找到函数";
        }

        private void RebuildTree()
        {
            _tree.Items.Clear();

            var root = BuildHierarchy(_rootFunctionName, 0);
            if (root == null)
            {
                _tree.Items.Add(new TreeViewItem { Header = "无调用关系数据" });
                return;
            }

            var rootNode = CreateTreeNode(root);
            _tree.Items.Add(rootNode);
        }

        /// <summary>构建调用层次。</summary>
        private CallHierarchyItem BuildHierarchy(string funcName, int depth)
        {
            if (depth > 3) return null; // 限制递归深度

            var item = new CallHierarchyItem
            {
                Name = funcName,
                Kind = "function",
                Line = FindFunctionLine(funcName)
            };

            if (_direction == CallHierarchyDirection.Incoming)
            {
                // 查找调用了 funcName 的函数
                var callers = FindCallers(funcName);
                foreach (var caller in callers)
                {
                    var child = BuildHierarchy(caller, depth + 1);
                    if (child != null) item.Children.Add(child);
                }
            }
            else
            {
                // 查找 funcName 调用的函数
                var callees = FindCallees(funcName);
                foreach (var callee in callees)
                {
                    var child = BuildHierarchy(callee, depth + 1);
                    if (child != null) item.Children.Add(child);
                }
            }

            return item;
        }

        /// <summary>查找谁调用了指定函数。</summary>
        private List<string> FindCallers(string funcName)
        {
            var callers = new List<string>();
            var text = _document.Text;
            var defunRegex = new Regex(@"\(defun\s+(\S+)", RegexOptions.IgnoreCase);
            var defunMatches = defunRegex.Matches(text);

            foreach (Match defun in defunMatches)
            {
                string defName = defun.Groups[1].Value;
                if (defName == funcName) continue;

                // 查找此函数体内是否调用了 funcName
                int bodyStart = defun.Index;
                int bodyEnd = text.IndexOf('\n', bodyStart);
                if (bodyEnd < 0) bodyEnd = text.Length;

                // 搜索整个函数体（到下一个 defun 或文件结尾）
                int nextDefun = text.IndexOf("(defun", bodyEnd, StringComparison.OrdinalIgnoreCase);
                if (nextDefun < 0) nextDefun = text.Length;
                string body = text.Substring(bodyStart, nextDefun - bodyStart);

                if (body.Contains("(" + funcName + " ") || body.Contains("(" + funcName + "\n") || body.Contains("(" + funcName + ")"))
                {
                    if (!callers.Contains(defName)) callers.Add(defName);
                }
            }
            return callers;
        }

        /// <summary>查找指定函数调用了哪些函数。</summary>
        private List<string> FindCallees(string funcName)
        {
            var callees = new List<string>();
            var text = _document.Text;

            // 找到 funcName 的函数体
            int defunIdx = text.IndexOf("(defun " + funcName, StringComparison.OrdinalIgnoreCase);
            if (defunIdx < 0) return callees;

            int nextDefun = text.IndexOf("(defun", defunIdx + 7, StringComparison.OrdinalIgnoreCase);
            if (nextDefun < 0) nextDefun = text.Length;
            string body = text.Substring(defunIdx, nextDefun - defunIdx);

            // 提取所有函数调用
            var callRegex = new Regex(@"\(([a-zA-Z_][a-zA-Z0-9_\-]*)[\s\)]");
            var matches = callRegex.Matches(body);
            var knownFuncs = new HashSet<string>();

            // 收集文档中所有 defun 名
            var allDefun = new Regex(@"\(defun\s+(\S+)").Matches(text);
            foreach (Match m in allDefun) knownFuncs.Add(m.Groups[1].Value);

            foreach (Match call in matches)
            {
                string callee = call.Groups[1].Value;
                if (callee != funcName && !callees.Contains(callee)
                    && !IsLispBuiltin(callee))
                {
                    callees.Add(callee);
                }
            }
            return callees;
        }

        private bool IsLispBuiltin(string name)
        {
            var builtins = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "defun","setq","if","cond","while","repeat","progn","let","lambda","and","or","not",
                "+","-","*","/","=","<",">","<=",">=","/=","princ","print","strcat","strlen","substr",
                "list","car","cdr","cons","append","nth","foreach","mapcar","apply","vl-load-all",
                "vl-load-com","command","entget","entmake","entmod","entdel","ssget","ssadd","ssname"
            };
            return builtins.Contains(name);
        }

        private int FindFunctionLine(string funcName)
        {
            var text = _document.Text;
            int idx = text.IndexOf("(defun " + funcName, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return 0;
            return _document.GetLocation(idx).Line;
        }

        private TreeViewItem CreateTreeNode(CallHierarchyItem item)
        {
            var node = new TreeViewItem
            {
                Header = item.Name + "  (行 " + item.Line + ")"
            };
            foreach (var child in item.Children)
            {
                node.Items.Add(CreateTreeNode(child));
            }
            return node;
        }
    }
#endif // CallHierarchyWindow

    // ════════════════════════════════════════════════════════════════════
    //  16. Local History 文件编辑历史快照 — 参考: src/vs/workbench/contrib/localHistory/
    //  VS Code 的 Local History：自动在编辑时保存文件快照，
    //  可以随时回看历史版本或与当前版本对比。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>文件历史快照。</summary>
#if false // DUPLICATE LocalHistoryEntry
    public sealed class LocalHistoryEntry
    {
        public string FilePath { get; set; }
        public string SnapshotPath { get; set; }
        public DateTime Timestamp { get; set; }
        public int LineCount { get; set; }
        public string Preview { get; set; }
    }
#endif // LocalHistoryEntry

    /// <summary>
    /// 本地历史服务。对应 VS Code 的 LocalHistoryService。
    /// 每隔一定时间或在保存时自动保存文件快照。
    /// </summary>
#if false // DUPLICATE LocalHistoryService
    public sealed class LocalHistoryService
    {
        private static LocalHistoryService _instance;
        public static LocalHistoryInstance Instance => _instance != null ? new LocalHistoryInstance(_instance) : new LocalHistoryInstance(null);

        private readonly string _historyRoot;
        private readonly Dictionary<string, DateTime> _lastSnapshot = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly DispatcherTimer _timer;
        private readonly int _maxEntries = 50;
        private readonly long _maxAgeDays = 30;

        public LocalHistoryService()
        {
            _instance = this;
            _historyRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FreePressIDE", "localHistory");

            if (!Directory.Exists(_historyRoot))
                Directory.CreateDirectory(_historyRoot);

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
            _timer.Tick += (s, e) => { _timer.Stop(); SnapshotAllOpenFiles(); _timer.Start(); };
        }

        /// <summary>启动自动快照。</summary>
        public void Start()
        {
            _timer.Start();
        }

        /// <summary>停止自动快照。</summary>
        public void Stop()
        {
            _timer.Stop();
        }

        /// <summary>为指定文件创建快照。</summary>
        public LocalHistoryEntry CreateSnapshot(string filePath, string content)
        {
            if (string.IsNullOrEmpty(filePath) || content == null) return null;

            // 节流：同一文件 5 分钟内不重复快照
            if (_lastSnapshot.TryGetValue(filePath, out DateTime last) &&
                (DateTime.Now - last).TotalMinutes < 5)
                return null;

            _lastSnapshot[filePath] = DateTime.Now;

            try
            {
                string fileHash = Math.Abs(filePath.GetHashCode()).ToString("x");
                string dir = Path.Combine(_historyRoot, fileHash);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string fileName = Path.GetFileNameWithoutExtension(filePath) + "_" + timestamp + Path.GetExtension(filePath);
                string snapshotPath = Path.Combine(dir, fileName);

                File.WriteAllText(snapshotPath, content, Encoding.UTF8);

                // 清理旧快照
                CleanupOldSnapshots(dir, filePath);

                return new LocalHistoryEntry
                {
                    FilePath = filePath,
                    SnapshotPath = snapshotPath,
                    Timestamp = DateTime.Now,
                    LineCount = content.Split('\n').Length,
                    Preview = content.Length > 200 ? content.Substring(0, 200) : content
                };
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>获取文件的历史快照列表。</summary>
        public List<LocalHistoryEntry> GetHistory(string filePath)
        {
            var result = new List<LocalHistoryEntry>();
            if (string.IsNullOrEmpty(filePath)) return result;

            try
            {
                string fileHash = Math.Abs(filePath.GetHashCode()).ToString("x");
                string dir = Path.Combine(_historyRoot, fileHash);
                if (!Directory.Exists(dir)) return result;

                foreach (var file in Directory.GetFiles(dir).OrderByDescending(f => File.GetLastWriteTime(f)))
                {
                    try
                    {
                        string content = File.ReadAllText(file, Encoding.UTF8);
                        result.Add(new LocalHistoryEntry
                        {
                            FilePath = filePath,
                            SnapshotPath = file,
                            Timestamp = File.GetLastWriteTime(file),
                            LineCount = content.Split('\n').Length,
                            Preview = content.Length > 200 ? content.Substring(0, 200) : content
                        });
                    }
                    catch { }
                }
            }
            catch { }

            return result;
        }

        /// <summary>恢复指定快照的内容。</summary>
        public string RestoreSnapshot(LocalHistoryEntry entry)
        {
            if (entry == null || !File.Exists(entry.SnapshotPath)) return null;
            return File.ReadAllText(entry.SnapshotPath, Encoding.UTF8);
        }

        /// <summary>清理旧快照。</summary>
        private void CleanupOldSnapshots(string dir, string filePath)
        {
            try
            {
                var files = Directory.GetFiles(dir)
                    .OrderByDescending(f => File.GetLastWriteTime(f))
                    .ToList();

                // 保留最近 maxEntries 个
                if (files.Count > _maxEntries)
                {
                    for (int i = _maxEntries; i < files.Count; i++)
                    {
                        try { File.Delete(files[i]); } catch { }
                    }
                }

                // 清理超过 maxAgeDays 的
                var cutoff = DateTime.Now.AddDays(-_maxAgeDays);
                foreach (var file in Directory.GetFiles(dir))
                {
                    if (File.GetLastWriteTime(file) < cutoff)
                    {
                        try { File.Delete(file); } catch { }
                    }
                }
            }
            catch { }
        }

        /// <summary>为所有打开的文件创建快照。</summary>
        public void SnapshotAllOpenFiles()
        {
            // 由 MainWindow 注入实际文件列表
            OnSnapshotTimer?.Invoke();
        }

        /// <summary>快照定时器回调（由 MainWindow 注入）。</summary>
        public Action OnSnapshotTimer;

        /// <summary>手动保存快照。</summary>
        public void SaveSnapshotNow(string filePath, string content)
        {
            CreateSnapshot(filePath, content);
        }
    }
#endif // LocalHistoryService

    /// <summary>本地历史服务的包装实例（兼容单例模式）。</summary>
    public sealed class LocalHistoryInstance
    {
        private readonly LocalHistoryService _service;

        public LocalHistoryInstance(LocalHistoryService service) { _service = service; }

        public LocalHistoryEntry CreateSnapshot(string filePath, string content)
            => _service?.CreateSnapshot(filePath, content);
        public List<LocalHistoryEntry> GetHistory(string filePath)
            => _service?.GetHistory(filePath) ?? new List<LocalHistoryEntry>();
        public string RestoreSnapshot(LocalHistoryEntry entry)
            => _service?.RestoreSnapshot(entry);
        public void SaveSnapshotNow(string filePath, string content)
            => _service?.SaveSnapshotNow(filePath, content);
        public void Start() => _service?.Start();
        public void Stop() => _service?.Stop();
    }

    // ════════════════════════════════════════════════════════════════════
    //  本地历史浏览窗口
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 本地历史浏览窗口。列出文件的历史快照，支持恢复和对比。
    /// </summary>
    public sealed class LocalHistoryWindow : Window
    {
        private readonly ListBox _historyList;
        private readonly TextEditor _preview;
        private readonly string _filePath;

        public LocalHistoryWindow(string filePath)
        {
            _filePath = filePath;

            Title = "本地历史 - " + Path.GetFileName(filePath);
            Width = 900;
            Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            var root = new DockPanel();

            // 工具栏
            var toolbar = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(toolbar, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(toolbar, Dock.Top);

            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            var title = new TextBlock
            {
                Text = "文件历史快照（" + Path.GetFileName(filePath) + "）",
                FontSize = 12
            };
            IdeTheme.ForeDim(title);
            bar.Children.Add(title);
            toolbar.Child = bar;
            root.Children.Add(toolbar);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // 历史列表
            _historyList = new ListBox { FontSize = 11 };
            IdeTheme.Bind(_historyList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            IdeTheme.Bind(_historyList, ListBox.ForegroundProperty, IdeTheme.PanelTextKey);

            var history = LocalHistoryService.Instance.GetHistory(filePath);
            foreach (var entry in history)
            {
                _historyList.Items.Add(entry.Timestamp.ToString("yyyy-MM-dd HH:mm:ss") + " (" + entry.LineCount + " 行)");
            }

            _historyList.SelectionChanged += (s, e) =>
            {
                int idx = _historyList.SelectedIndex;
                if (idx >= 0 && idx < history.Count)
                {
                    _preview.Text = File.ReadAllText(history[idx].SnapshotPath, Encoding.UTF8);
                }
            };

            Grid.SetColumn(_historyList, 0);
            grid.Children.Add(_historyList);

            // 预览
            _preview = new TextEditor
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                ShowLineNumbers = true,
                IsReadOnly = true
            };
            IdeTheme.Bind(_preview, TextEditor.BackgroundProperty, IdeTheme.BackgroundKey);
            Grid.SetColumn(_preview, 1);
            grid.Children.Add(_preview);

            root.Children.Add(grid);

            // 底部操作栏
            var bottomBar = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(bottomBar, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(bottomBar, Dock.Bottom);

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

            var restoreBtn = new Button
            {
                Content = "恢复此版本",
                Padding = new Thickness(12, 2, 12, 2),
                Margin = new Thickness(0, 0, 4, 0)
            };
            restoreBtn.Click += (s, e) =>
            {
                int idx = _historyList.SelectedIndex;
                if (idx >= 0 && idx < history.Count)
                {
                    string content = File.ReadAllText(history[idx].SnapshotPath, Encoding.UTF8);
                    OnRestore?.Invoke(content);
                    Close();
                }
            };
            btnPanel.Children.Add(restoreBtn);

            var closeBtn = new Button
            {
                Content = "关闭",
                Padding = new Thickness(12, 2, 12, 2)
            };
            closeBtn.Click += (s, e) => Close();
            btnPanel.Children.Add(closeBtn);

            bottomBar.Child = btnPanel;
            root.Children.Add(bottomBar);

            Content = root;

            if (history.Count > 0)
            {
                _historyList.SelectedIndex = 0;
            }
        }

        /// <summary>恢复事件。</summary>
        public event Action<string> OnRestore;
    }
}
