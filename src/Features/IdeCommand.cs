using System;
using System.Collections.Generic;
using System.Linq;

namespace FreePressIde.Features
{
    /// <summary>一条 IDE 命令：菜单、命令面板、快捷键、VS Code 扩展里的 contributes.commands 都指向它。</summary>
    public sealed class IdeCommand
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Category { get; set; }
        /// <summary>快捷键提示（如 "Ctrl+B"），只用于显示；实际绑定在 MainWindow/编辑器上。</summary>
        public string KeyHint { get; set; }
        /// <summary>来源：builtin / vscode:扩展名 — 面板里能看出这条命令是谁提供的。</summary>
        public string Source { get; set; }

        private readonly Action _execute;
        private readonly Func<bool> _canExecute;

        public IdeCommand(string id, string title, string category, string keyHint, Action execute, Func<bool> canExecute = null, string source = "builtin")
        {
            Id = id;
            Title = title;
            Category = category;
            KeyHint = keyHint;
            _execute = execute;
            _canExecute = canExecute;
            Source = source;
        }

        public bool CanExecute
        {
            get
            {
                try { return _canExecute == null || _canExecute(); }
                catch { return false; }
            }
        }

        public void Execute()
        {
            if (_execute != null)
            {
                _execute();
            }
        }

        public string DisplayPath
        {
            get
            {
                return string.IsNullOrEmpty(Category) ? Title : Category + ": " + Title;
            }
        }
    }

    /// <summary>命令注册表（单例）。重复注册同一 Id 会覆盖，方便插件热覆盖内置行为。</summary>
    public sealed class CommandRegistry
    {
        private static readonly CommandRegistry _instance = new CommandRegistry();
        private readonly List<IdeCommand> _commands = new List<IdeCommand>();
        private readonly object _lock = new object();

        public static CommandRegistry Instance
        {
            get { return _instance; }
        }

        public event Action Changed;

        public void Register(IdeCommand command)
        {
            if (command == null || string.IsNullOrEmpty(command.Id))
            {
                return;
            }
            lock (_lock)
            {
                int index = _commands.FindIndex(c => string.Equals(c.Id, command.Id, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                {
                    _commands[index] = command;
                }
                else
                {
                    _commands.Add(command);
                }
            }
            RaiseChanged();
        }

        public void RegisterRange(IEnumerable<IdeCommand> commands)
        {
            foreach (IdeCommand command in commands)
            {
                Register(command);
            }
        }

        public void UnregisterBySource(string source)
        {
            lock (_lock)
            {
                _commands.RemoveAll(c => string.Equals(c.Source, source, StringComparison.OrdinalIgnoreCase));
            }
            RaiseChanged();
        }

        public IList<IdeCommand> All
        {
            get
            {
                lock (_lock)
                {
                    return _commands.ToList();
                }
            }
        }

        public IdeCommand Find(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }
            lock (_lock)
            {
                return _commands.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
            }
        }

        public bool Run(string id)
        {
            IdeCommand command = Find(id);
            if (command == null || !command.CanExecute)
            {
                return false;
            }
            command.Execute();
            return true;
        }

        public bool ExecuteCommand(string id, params object[] args)
        {
            return Run(id);
        }

        private void RaiseChanged()
        {
            Action handler = Changed;
            if (handler != null)
            {
                try { handler(); } catch { }
            }
        }

        /// <summary>
        /// 模糊匹配打分：命中越靠前、越连续，分越高；0 表示不匹配。
        /// 命令面板/快速打开/大纲共用一套匹配，输入 "fmt" 也能命中 "格式化文档"。
        /// </summary>
        public static int Score(string query, string text)
        {
            if (string.IsNullOrEmpty(query))
            {
                return 1;
            }
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }
            int score = 0;
            int ti = 0;
            int consecutive = 0;
            for (int qi = 0; qi < query.Length; qi++)
            {
                char q = char.ToLowerInvariant(query[qi]);
                if (q == ' ')
                {
                    continue;
                }
                bool found = false;
                while (ti < text.Length)
                {
                    char t = char.ToLowerInvariant(text[ti]);
                    ti++;
                    if (t == q)
                    {
                        found = true;
                        consecutive++;
                        score += 10 + consecutive * 4;
                        if (ti <= 2)
                        {
                            score += 12;   // 开头命中额外加分
                        }
                        break;
                    }
                    consecutive = 0;
                }
                if (!found)
                {
                    return 0;
                }
            }
            // 完全相等/前缀命中优先
            if (string.Equals(query, text, StringComparison.OrdinalIgnoreCase))
            {
                score += 100;
            }
            else if (text.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            {
                score += 50;
            }
            return score;
        }
    }
}
