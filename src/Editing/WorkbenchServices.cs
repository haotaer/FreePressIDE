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

    /// <summary>通知条目。</summary>

    /// <summary>
    /// 通知服务。对应 VS Code 的 INotificationService。
    /// 在主窗口右下角弹出 Toast 通知。
    /// </summary>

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

    /// <summary>
    /// 调用层次窗口。对应 VS Code 的 CallHierarchyPeekWidget。
    /// </summary>

    // ════════════════════════════════════════════════════════════════════
    //  16. Local History 文件编辑历史快照 — 参考: src/vs/workbench/contrib/localHistory/
    //  VS Code 的 Local History：自动在编辑时保存文件快照，
    //  可以随时回看历史版本或与当前版本对比。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>文件历史快照。</summary>

    /// <summary>
    /// 本地历史服务。对应 VS Code 的 LocalHistoryService。
    /// 每隔一定时间或在保存时自动保存文件快照。
    /// </summary>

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
