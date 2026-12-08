using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: VS Code drag&drop + tab reorder + file open
    //  参考: src/vs/workbench/browser/parts/editor/
    //
    //  拖放编辑增强：
    //  1. 从资源管理器拖放文件到编辑器打开
    //  2. 编辑器标签拖拽重排序
    //  3. 从外部拖放文件打开
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 编辑器标签项。支持拖拽重排序。
    /// </summary>
    public sealed class EditorTabItem
    {
        public string FilePath { get; set; }
        public string Title { get; set; }
        public bool IsModified { get; set; }
        public string ToolTip => FilePath;

        public string DisplayTitle => Title + (IsModified ? " ●" : "");
    }

    /// <summary>
    /// 标签栏服务。管理编辑器标签的打开/关闭/排序。
    /// </summary>
    public sealed class EditorTabBarService
    {
        private static readonly Lazy<EditorTabBarService> _instance =
            new Lazy<EditorTabBarService>(() => new EditorTabBarService());
        public static EditorTabBarService Instance => _instance.Value;

        private readonly ObservableCollection<EditorTabItem> _tabs = new ObservableCollection<EditorTabItem>();
        public ReadOnlyObservableCollection<EditorTabItem> Tabs { get; }

        public event Action<EditorTabItem> OnTabOpened;
        public event Action<EditorTabItem> OnTabClosed;
        public event Action<int, int> OnTabMoved; // from, to
        public event Action<EditorTabItem> OnTabActivated;

        private int _activeIndex = -1;
        public int ActiveIndex
        {
            get => _activeIndex;
            set { _activeIndex = value; if (value >= 0 && value < _tabs.Count) OnTabActivated?.Invoke(_tabs[value]); }
        }

        private EditorTabBarService()
        {
            Tabs = new ReadOnlyObservableCollection<EditorTabItem>(_tabs);
        }

        /// <summary>打开文件（如果已打开则激活）。</summary>
        public void OpenFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return;

            var existing = _tabs.FirstOrDefault(t => t.FilePath == filePath);
            if (existing != null)
            {
                ActiveIndex = _tabs.IndexOf(existing);
                return;
            }

            var tab = new EditorTabItem
            {
                FilePath = filePath,
                Title = Path.GetFileName(filePath),
                IsModified = false
            };
            _tabs.Add(tab);
            OnTabOpened?.Invoke(tab);
            ActiveIndex = _tabs.Count - 1;
        }

        /// <summary>关闭标签。</summary>
        public void CloseTab(int index)
        {
            if (index < 0 || index >= _tabs.Count) return;
            var tab = _tabs[index];
            _tabs.RemoveAt(index);
            OnTabClosed?.Invoke(tab);

            if (ActiveIndex == index)
            {
                ActiveIndex = Math.Min(index, _tabs.Count - 1);
            }
            else if (ActiveIndex > index)
            {
                ActiveIndex--;
            }
        }

        /// <summary>关闭指定文件的标签。</summary>
        public void CloseFile(string filePath)
        {
            var idx = _tabs.ToList().FindIndex(t => t.FilePath == filePath);
            if (idx >= 0) CloseTab(idx);
        }

        /// <summary>移动标签（拖拽重排序）。</summary>
        public void MoveTab(int fromIndex, int toIndex)
        {
            if (fromIndex < 0 || fromIndex >= _tabs.Count) return;
            if (toIndex < 0 || toIndex >= _tabs.Count) return;
            if (fromIndex == toIndex) return;

            var item = _tabs[fromIndex];
            _tabs.RemoveAt(fromIndex);
            _tabs.Insert(toIndex, item);
            OnTabMoved?.Invoke(fromIndex, toIndex);
            ActiveIndex = toIndex;
        }

        /// <summary>标记文件已修改。</summary>
        public void SetModified(string filePath, bool modified)
        {
            var tab = _tabs.FirstOrDefault(t => t.FilePath == filePath);
            if (tab != null) tab.IsModified = modified;
        }
    }

    /// <summary>
    /// 拖放打开文件服务。
    /// 将外部拖入的文件路径在编辑器中打开。
    /// </summary>
    public sealed class DragDropFileService
    {
        private static readonly Lazy<DragDropFileService> _instance =
            new Lazy<DragDropFileService>(() => new DragDropFileService());
        public static DragDropFileService Instance => _instance.Value;

        private DragDropFileService() { }

        public event Action<string[]> OnFilesDropped;

        /// <summary>处理拖放事件。</summary>
        public void HandleDrop(DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0)
                {
                    OnFilesDropped?.Invoke(files);
                    e.Handled = true;
                }
            }
        }

        /// <summary>处理拖放预览（显示拖放效果）。</summary>
        public void HandleDragOver(DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
        }

        /// <summary>过滤合法的可打开文件。</summary>
        public string[] FilterOpenableFiles(string[] files)
        {
            var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".cs", ".lsp", ".m", ".dcl", ".fas", ".vlx", ".prj", ".prv",
                ".xaml", ".xml", ".json", ".txt", ".md", ".csproj",
                ".lsp", ".lua", ".py", ".js", ".ts", ".html", ".css",
                ".cpp", ".c", ".h", ".hpp", ".rs", ".go", ".java"
            };

            var result = new List<string>();
            foreach (var file in files)
            {
                try
                {
                    if (Directory.Exists(file))
                    {
                        // 目录：添加目录下所有文件
                        result.AddRange(Directory.GetFiles(file, "*.*", SearchOption.TopDirectoryOnly)
                            .Where(f => extensions.Contains(Path.GetExtension(f))));
                    }
                    else if (File.Exists(file) && extensions.Contains(Path.GetExtension(file)))
                    {
                        result.Add(file);
                    }
                }
                catch { }
            }
            return result.ToArray();
        }
    }
}
