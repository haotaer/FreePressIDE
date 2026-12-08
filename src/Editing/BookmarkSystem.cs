using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: VS Code Bookmarks 扩展 + JetBrains Bookmarks
    //  参考: src/vs/workbench/contrib/codeEditor/
    //
    //  书签系统：行级标记、标签式分组、跳转导航、持久化。
    //  支持：添加/删除/切换书签、书签列表、标签分组、
    //  跳转上一个/下一个、书签持久化到 .fpmarks 文件。
    // ════════════════════════════════════════════════════════════════

    /// <summary>书签标签颜色。</summary>
    public enum BookmarkColor { Default, Red, Green, Blue, Yellow, Purple, Orange }

    /// <summary>
    /// 书签项。对应 VS Code 的 Bookmark / JetBrains 的 LineBookmark。
    /// </summary>
    public sealed class BookmarkItem
    {
        /// <summary>唯一 ID。</summary>
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>文件路径（绝对）。</summary>
        public string FilePath { get; set; }

        /// <summary>行号（1-based）。</summary>
        public int Line { get; set; }

        /// <summary>列号（1-based）。</summary>
        public int Column { get; set; }

        /// <summary>书签标签。</summary>
        public string Label { get; set; }

        /// <summary>书签颜色。</summary>
        public BookmarkColor Color { get; set; } = BookmarkColor.Default;

        /// <summary>备注。</summary>
        public string Description { get; set; }

        /// <summary>创建时间。</summary>
        public DateTime CreatedAt { get; set; } = DateTime.Now;

        /// <summary>行内容快照（用于预览）。</summary>
        public string LinePreview { get; set; }

        public string DisplayLabel => !string.IsNullOrEmpty(Label) ? Label : $"行 {Line}";
        public string DisplayPath => string.IsNullOrEmpty(FilePath) ? "(无)" : Path.GetFileName(FilePath) + $":{Line}";
    }

    /// <summary>
    /// 书签管理服务。对应 VS Code Bookmarks 扩展的核心逻辑。
    /// </summary>
    public sealed class BookmarkService
    {
        private static readonly Lazy<BookmarkService> _instance = new Lazy<BookmarkService>(() => new BookmarkService());
        public static BookmarkService Instance => _instance.Value;

        private readonly ObservableCollection<BookmarkItem> _bookmarks = new ObservableCollection<BookmarkItem>();
        public ReadOnlyObservableCollection<BookmarkItem> Bookmarks { get; }

        private readonly Dictionary<string, BookmarkColor> _labelColors = new Dictionary<string, BookmarkColor>();
        private string _marksFilePath;

        public event Action<BookmarkItem> OnBookmarkAdded;
        public event Action<BookmarkItem> OnBookmarkRemoved;
        public event Action OnBookmarksChanged;

        private BookmarkService()
        {
            Bookmarks = new ReadOnlyObservableCollection<BookmarkItem>(_bookmarks);
            _marksFilePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "FreePressIDE", "bookmarks.fpmarks");
        }

        /// <summary>设置书签持久化文件路径。</summary>
        public void SetMarksFile(string path)
        {
            _marksFilePath = path;
        }

        /// <summary>切换书签（有则删除，无则添加）。</summary>
        public void ToggleBookmark(string filePath, int line, int column = 1, string lineText = null)
        {
            var existing = _bookmarks.FirstOrDefault(b =>
                b.FilePath == filePath && b.Line == line);
            if (existing != null)
                RemoveBookmark(existing.Id);
            else
                AddBookmark(filePath, line, column, lineText);
        }

        /// <summary>添加书签。</summary>
        public void AddBookmark(string filePath, int line, int column = 1, string lineText = null,
            string label = null, BookmarkColor color = BookmarkColor.Default, string description = null)
        {
            if (string.IsNullOrEmpty(filePath) || line < 1) return;

            // 避免重复
            if (_bookmarks.Any(b => b.FilePath == filePath && b.Line == line)) return;

            var item = new BookmarkItem
            {
                FilePath = filePath,
                Line = line,
                Column = column,
                Label = label,
                Color = color,
                Description = description,
                LinePreview = lineText?.Trim()
            };

            _bookmarks.Add(item);
            OnBookmarkAdded?.Invoke(item);
            OnBookmarksChanged?.Invoke();
            Save();
        }

        /// <summary>删除书签。</summary>
        public void RemoveBookmark(string id)
        {
            var item = _bookmarks.FirstOrDefault(b => b.Id == id);
            if (item == null) return;
            _bookmarks.Remove(item);
            OnBookmarkRemoved?.Invoke(item);
            OnBookmarksChanged?.Invoke();
            Save();
        }

        /// <summary>清除指定文件的所有书签。</summary>
        public void ClearBookmarks(string filePath)
        {
            var toRemove = _bookmarks.Where(b => b.FilePath == filePath).ToList();
            foreach (var item in toRemove)
            {
                _bookmarks.Remove(item);
                OnBookmarkRemoved?.Invoke(item);
            }
            if (toRemove.Count > 0)
            {
                OnBookmarksChanged?.Invoke();
                Save();
            }
        }

        /// <summary>清除所有书签。</summary>
        public void ClearAll()
        {
            while (_bookmarks.Count > 0)
                _bookmarks.RemoveAt(0);
            OnBookmarksChanged?.Invoke();
            Save();
        }

        /// <summary>获取文件的书签。</summary>
        public List<BookmarkItem> GetBookmarks(string filePath)
        {
            return _bookmarks.Where(b => b.FilePath == filePath).OrderBy(b => b.Line).ToList();
        }

        /// <summary>跳转到下一个书签。</summary>
        public BookmarkItem NextBookmark(string currentFilePath, int currentLine)
        {
            // 优先同文件后续行
            var same = _bookmarks
                .Where(b => b.FilePath == currentFilePath && b.Line > currentLine)
                .OrderBy(b => b.Line)
                .FirstOrDefault();
            if (same != null) return same;

            // 其次同文件开头
            same = _bookmarks
                .Where(b => b.FilePath == currentFilePath)
                .OrderBy(b => b.Line)
                .FirstOrDefault();
            if (same != null) return same;

            // 最后其他文件的第一个
            return _bookmarks.FirstOrDefault();
        }

        /// <summary>跳转到上一个书签。</summary>
        public BookmarkItem PreviousBookmark(string currentFilePath, int currentLine)
        {
            var same = _bookmarks
                .Where(b => b.FilePath == currentFilePath && b.Line < currentLine)
                .OrderByDescending(b => b.Line)
                .FirstOrDefault();
            if (same != null) return same;

            same = _bookmarks
                .Where(b => b.FilePath == currentFilePath)
                .OrderByDescending(b => b.Line)
                .FirstOrDefault();
            if (same != null) return same;

            return _bookmarks.LastOrDefault();
        }

        /// <summary>保存书签到文件。</summary>
        public void Save()
        {
            try
            {
                var dir = Path.GetDirectoryName(_marksFilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var json = JsonSerializer.Serialize(_bookmarks.Select(b => new
                {
                    b.Id, b.FilePath, b.Line, b.Column, b.Label, b.Color, b.Description, b.CreatedAt, b.LinePreview
                }), new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_marksFilePath, json);
            }
            catch { }
        }

        /// <summary>从文件加载书签。</summary>
        public void Load()
        {
            try
            {
                if (!File.Exists(_marksFilePath)) return;
                var json = File.ReadAllText(_marksFilePath);
                var items = JsonSerializer.Deserialize<List<BookmarkItem>>(json);
                if (items == null) return;
                _bookmarks.Clear();
                foreach (var item in items)
                    _bookmarks.Add(item);
                OnBookmarksChanged?.Invoke();
            }
            catch { }
        }
    }

    /// <summary>
    /// 书签装饰器。在编辑器左边距渲染书签图标。
    /// 对应 VS Code 的 gutter decoration。
    /// </summary>
    public sealed class BookmarkMarginRenderer
    {
        private readonly TextEditor _editor;
        private readonly BookmarkService _service;

        public BookmarkMarginRenderer(TextEditor editor)
        {
            _editor = editor;
            _service = BookmarkService.Instance;
        }

        /// <summary>获取指定行是否有书签。</summary>
        public bool HasBookmark(int line)
        {
            return _service.Bookmarks.Any(b =>
                b.FilePath == GetFilePath() && b.Line == line);
        }

        /// <summary>获取书签显示文本（用于左边距 glyph）。</summary>
        public string GetGlyph(int line)
        {
            return HasBookmark(line) ? "◆" : null;
        }

        private string GetFilePath()
        {
            return _editor is CodeEditor ce ? ce.FilePath : null;
        }
    }

    /// <summary>
    /// 书签列表面板。显示所有书签，双击跳转。
    /// 对应 VS Code 的 Bookmarks 侧边栏 + JetBrains 的 Favorites。
    /// </summary>
    public sealed class BookmarksPanel : Window
    {
        private readonly ListBox _list;
        private readonly BookmarkService _service;
        public Action<string, int, int> OnNavigate { get; set; }

        public BookmarksPanel()
        {
            Title = "书签";
            Width = 500;
            Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            _service = BookmarkService.Instance;

            var grid = new Grid { Margin = new Thickness(4) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 工具栏
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var btnAdd = new Button { Content = "＋ 添加书签", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnRemove = new Button { Content = "－ 删除", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnClear = new Button { Content = "✕ 清空", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnRefresh = new Button { Content = "⟳ 刷新", Padding = new Thickness(8, 2, 8, 2) };

            toolbar.Children.Add(btnAdd);
            toolbar.Children.Add(btnRemove);
            toolbar.Children.Add(btnClear);
            toolbar.Children.Add(btnRefresh);
            Grid.SetRow(toolbar, 0);
            grid.Children.Add(toolbar);

            // 列表
            _list = new ListBox
            {
                ItemsSource = _service.Bookmarks,
                DisplayMemberPath = "DisplayPath"
            };
            Grid.SetRow(_list, 1);
            grid.Children.Add(_list);

            // 底部
            var status = new TextBlock
            {
                Text = $"共 {_service.Bookmarks.Count} 个书签",
                Margin = new Thickness(0, 4, 0, 0),
                Foreground = Brushes.Gray
            };
            Grid.SetRow(status, 2);
            grid.Children.Add(status);

            Content = grid;

            // 事件
            _list.MouseDoubleClick += (s, e) =>
            {
                if (_list.SelectedItem is BookmarkItem item)
                    OnNavigate?.Invoke(item.FilePath, item.Line, item.Column);
            };

            btnRemove.Click += (s, e) =>
            {
                if (_list.SelectedItem is BookmarkItem item)
                    _service.RemoveBookmark(item.Id);
                status.Text = $"共 {_service.Bookmarks.Count} 个书签";
            };

            btnClear.Click += (s, e) =>
            {
                _service.ClearAll();
                status.Text = $"共 {_service.Bookmarks.Count} 个书签";
            };

            btnRefresh.Click += (s, e) =>
            {
                _list.ItemsSource = null;
                _list.ItemsSource = _service.Bookmarks;
                status.Text = $"共 {_service.Bookmarks.Count} 个书签";
            };

            _service.OnBookmarksChanged += () =>
            {
                Dispatcher.Invoke(() =>
                {
                    _list.ItemsSource = null;
                    _list.ItemsSource = _service.Bookmarks;
                    status.Text = $"共 {_service.Bookmarks.Count} 个书签";
                });
            };
        }
    }
}
