using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace FreePressIde.Project
{
    /// <summary>
    /// 监视工程目录的结构变化（新增 / 删除 / 重命名），节流后通知界面刷新。
    ///
    /// 只听 FileName + DirectoryName，不听 LastWrite：否则每次 Ctrl+S 都会重建工程树，
    /// 闪烁且会打断正在编辑的节点。bin/obj/.git/.freepress 的变化一律忽略。
    /// </summary>
    public sealed class ProjectWatcher : IDisposable
    {
        private FileSystemWatcher _watcher;
        private Timer _timer;
        private string _pending;
        private readonly object _gate = new object();

        /// <summary>结构变化稳定后触发，参数是变化涉及的路径（可能为目录）。</summary>
        public event Action<string> Changed;

        public string Root { get; private set; }

        public void Watch(string root)
        {
            Stop();
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                return;
            }
            try
            {
                Root = Path.GetFullPath(root);
                _watcher = new FileSystemWatcher(Root)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                    InternalBufferSize = 32 * 1024
                };
                _watcher.Created += OnChanged;
                _watcher.Deleted += OnChanged;
                _watcher.Renamed += OnRenamed;
                _watcher.EnableRaisingEvents = true;
                _timer = new Timer(OnTimer, null, Timeout.Infinite, Timeout.Infinite);
            }
            catch
            {
                // 目录太大 / 没有权限：静默降级为手动刷新，不影响编辑
                Stop();
            }
        }

        private void OnChanged(object sender, FileSystemEventArgs e)
        {
            Enqueue(e.FullPath);
        }

        private void OnRenamed(object sender, RenamedEventArgs e)
        {
            Enqueue(e.FullPath);
        }

        private void Enqueue(string path)
        {
            if (IsIgnored(path))
            {
                return;
            }
            lock (_gate)
            {
                _pending = path;
            }
            try
            {
                _timer?.Change(700, Timeout.Infinite);
            }
            catch
            {
            }
        }

        private void OnTimer(object state)
        {
            string path;
            lock (_gate)
            {
                path = _pending;
                _pending = null;
            }
            if (path == null)
            {
                return;
            }
            Action<string> handler = Changed;
            if (handler != null)
            {
                try
                {
                    handler(path);
                }
                catch
                {
                }
            }
        }

        private bool IsIgnored(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return true;
            }
            string p = path.Replace('/', '\\');
            string[] segments = p.Split('\\');
            foreach (string segment in segments)
            {
                if (string.Equals(segment, "bin", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(segment, "obj", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(segment, ".git", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(segment, ".vs", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(segment, ".freepress", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(segment, "node_modules", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public void Stop()
        {
            try
            {
                if (_watcher != null)
                {
                    _watcher.EnableRaisingEvents = false;
                    _watcher.Created -= OnChanged;
                    _watcher.Deleted -= OnChanged;
                    _watcher.Renamed -= OnRenamed;
                    _watcher.Dispose();
                }
            }
            catch
            {
            }
            _watcher = null;
            try
            {
                if (_timer != null)
                {
                    _timer.Dispose();
                }
            }
            catch
            {
            }
            _timer = null;
            Root = null;
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
