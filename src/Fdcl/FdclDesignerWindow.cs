using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Editing;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// Fdcl 设计器窗口：可视化编辑 .fdcl 界面定义。
    /// 左侧控件目录 → 拖入中间设计画布 → 右侧属性面板。
    /// 与 DCL 设计器完全独立，使用 JSON 格式存储（而非 DCL 文本）。
    /// </summary>
    public sealed class FdclDesignerWindow : Window
    {
        private FdclDocument _doc = new FdclDocument();
        private FdclControl _root;
        private TreeView _tree;
        private ContentControl _preview;
        private HandyControl.Controls.PropertyGrid _propGrid; // HandyControl PropertyGrid 或回退
        private TextBox _codeView;
        private string _filePath;
        private bool _dirty;

        public FdclDesignerWindow()
        {
            Title = "Fdcl 界面设计器";
            Width = 1200;
            Height = 800;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            _root = new FdclControl(FdclControlType.Dialog)
            {
                Name = "MainDialog",
                Key = "main"
            };
            _root.Set("Title", "新对话框");
            _root.Set("Width", 400.0);
            _root.Set("Height", 300.0);
            _doc.Dialogs.Add(_root);
            BuildUi();
            RefreshTree();
            RefreshPreview();
        }

        private void BuildUi()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });

            // 左侧：控件目录
            var leftPanel = new StackPanel { Margin = new Thickness(4) };
            leftPanel.Children.Add(new TextBlock
            {
                Text = "控件目录",
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 4)
            });
            var catalogTree = new TreeView();
            foreach (string cat in FdclControlCatalog.Categories.Where(c => c != "全部"))
            {
                var catNode = new TreeViewItem { Header = cat, IsExpanded = false };
                foreach (var entry in FdclControlCatalog.ByCategory(cat))
                {
                    var item = new TreeViewItem { Header = entry.DisplayName, Tag = entry };
                    item.MouseDoubleClick += (s, e) =>
                    {
                        var ce = (item.Tag as FdclControlCatalog.CatalogEntry);
                        if (ce != null) AddControl(ce);
                    };
                    catNode.Items.Add(item);
                }
                catalogTree.Items.Add(catNode);
            }
            leftPanel.Children.Add(catalogTree);
            grid.Children.Add(leftPanel);
            Grid.SetColumn(leftPanel, 0);

            // 分隔条
            grid.Children.Add(new GridSplitter
            {
                Width = 5,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.LightGray
            });
            Grid.SetColumn(grid.Children[grid.Children.Count - 1], 1);

            // 中间：设计区（上方树 + 下方预览 + 底部代码）
            var centerGrid = new Grid();
            centerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            centerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) });
            centerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            centerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) });
            centerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(200) });

            _tree = new TreeView { Margin = new Thickness(2) };
            _tree.SelectedItemChanged += (s, e) => OnSelectNode();
            centerGrid.Children.Add(_tree);
            Grid.SetRow(_tree, 0);

            centerGrid.Children.Add(new GridSplitter
            {
                Height = 5,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.LightGray
            });
            Grid.SetRow(centerGrid.Children[centerGrid.Children.Count - 1], 1);

            _preview = new ContentControl
            {
                Margin = new Thickness(2),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch
            };
            centerGrid.Children.Add(_preview);
            Grid.SetRow(_preview, 2);

            centerGrid.Children.Add(new GridSplitter
            {
                Height = 5,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.LightGray
            });
            Grid.SetRow(centerGrid.Children[centerGrid.Children.Count - 1], 3);

            _codeView = new TextBox
            {
                Margin = new Thickness(2),
                FontFamily = new FontFamily("Consolas"),
                AcceptsReturn = true,
                IsReadOnly = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            centerGrid.Children.Add(_codeView);
            Grid.SetRow(_codeView, 4);

            grid.Children.Add(centerGrid);
            Grid.SetColumn(centerGrid, 2);

            // 分隔条
            grid.Children.Add(new GridSplitter
            {
                Width = 5,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.LightGray
            });
            Grid.SetColumn(grid.Children[grid.Children.Count - 1], 3);

            // 右侧：属性面板
            var rightPanel = new StackPanel { Margin = new Thickness(4) };
            rightPanel.Children.Add(new TextBlock
            {
                Text = "属性",
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 4)
            });
            _propGrid = new HandyControl.Controls.PropertyGrid { Margin = new Thickness(0, 0, 0, 8) };
            rightPanel.Children.Add(_propGrid);

            // 工具按钮
            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var btnNew = new Button { Content = "新建", Margin = new Thickness(0, 0, 4, 0) };
            btnNew.Click += (s, e) => NewFile();
            var btnOpen = new Button { Content = "打开", Margin = new Thickness(0, 0, 4, 0) };
            btnOpen.Click += (s, e) => OpenFile();
            var btnSave = new Button { Content = "保存", Margin = new Thickness(0, 0, 4, 0) };
            btnSave.Click += (s, e) => SaveFile();
            var btnPreview = new Button { Content = "预览运行", Margin = new Thickness(0, 0, 4, 0) };
            btnPreview.Click += (s, e) => PreviewRun();
            btnPanel.Children.Add(btnNew);
            btnPanel.Children.Add(btnOpen);
            btnPanel.Children.Add(btnSave);
            btnPanel.Children.Add(btnPreview);
            rightPanel.Children.Add(btnPanel);

            grid.Children.Add(rightPanel);
            Grid.SetColumn(rightPanel, 4);

            Content = grid;
        }

        // --- 控件操作 ---

        private void AddControl(FdclControlCatalog.CatalogEntry entry)
        {
            FdclControl parent = GetSelectedControl() ?? _root;
            if (!parent.IsContainer)
            {
                MessageBox.Show("请先选择一个容器控件。");
                return;
            }
            var ctrl = new FdclControl(entry.Type)
            {
                Key = "tile" + (CountAllControls(_root) + 1),
                Name = entry.DisplayName
            };
            if (entry.Type == FdclControlType.Button || entry.Type == FdclControlType.Label)
                ctrl.Set("Content", entry.DisplayName);
            parent.AddChild(ctrl);
            _dirty = true;
            RefreshTree();
            RefreshPreview();
            RefreshCode();
        }

        private FdclControl GetSelectedControl()
        {
            return _tree?.SelectedItem is TreeViewItem item ? item.Tag as FdclControl : null;
        }

        private static int CountAllControls(FdclControl root)
        {
            int count = 1;
            foreach (FdclControl c in root.Children) count += CountAllControls(c);
            return count;
        }

        // --- UI 刷新 ---

        private void RefreshTree()
        {
            _tree.Items.Clear();
            foreach (FdclControl d in _doc.Dialogs)
            {
                _tree.Items.Add(BuildTreeNode(d));
            }
            if (_tree.Items.Count > 0)
                (_tree.Items[0] as TreeViewItem)?.ExpandSubtree();
        }

        private static TreeViewItem BuildTreeNode(FdclControl ctrl)
        {
            var node = new TreeViewItem { Header = ctrl.DisplayName, Tag = ctrl };
            foreach (FdclControl child in ctrl.Children)
            {
                node.Items.Add(BuildTreeNode(child));
            }
            return node;
        }

        private void OnSelectNode()
        {
            FdclControl selected = GetSelectedControl();
            if (selected != null)
            {
                _propGrid.SelectedObject = new FdclControlAdapter(selected);
            }
        }

        private void RefreshPreview()
        {
            try
            {
                FdclRenderOptions opt = new FdclRenderOptions { UseHandyControl = true, Interactive = false };
                FrameworkElement content = FdclRenderer.Render(_root, opt);
                _preview.Content = content;
            }
            catch (Exception ex)
            {
                _preview.Content = new TextBlock { Text = "预览错误: " + ex.Message, Foreground = Brushes.Red };
            }
        }

        private void RefreshCode()
        {
            _codeView.Text = FdclSerializer.Serialize(_doc);
        }

        // --- 文件操作 ---

        private void NewFile()
        {
            _doc = new FdclDocument();
            _root = new FdclControl(FdclControlType.Dialog) { Name = "MainDialog", Key = "main" };
            _root.Set("Title", "新对话框");
            _root.Set("Width", 400.0);
            _root.Set("Height", 300.0);
            _doc.Dialogs.Add(_root);
            _filePath = null;
            _dirty = false;
            RefreshTree();
            RefreshPreview();
            RefreshCode();
        }

        private void OpenFile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Fdcl 文件 (*.fdcl)|*.fdcl|ODCl 文件 (*.odcl)|*.odcl|DCL 文件 (*.dcl)|*.dcl|LSP 文件 (*.lsp)|*.lsp|所有文件|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                string ext = Path.GetExtension(dlg.FileName).ToLowerInvariant();
                if (ext == ".fdcl")
                {
                    _doc = FdclSerializer.Deserialize(File.ReadAllText(dlg.FileName));
                }
                else
                {
                    _doc = OdclConverter.ConvertFromFile(dlg.FileName);
                }
                _filePath = dlg.FileName;
                _root = _doc.Dialogs.Count > 0 ? _doc.Dialogs[0] : _root;
                _dirty = false;
                RefreshTree();
                RefreshPreview();
                RefreshCode();
            }
        }

        private void SaveFile()
        {
            string path = _filePath;
            if (string.IsNullOrEmpty(path))
            {
                var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Fdcl 文件 (*.fdcl)|*.fdcl" };
                if (dlg.ShowDialog() != true) return;
                path = dlg.FileName;
            }
            File.WriteAllText(path, FdclSerializer.Serialize(_doc));
            _filePath = path;
            _dirty = false;
        }

        private void PreviewRun()
        {
            try
            {
                var runtime = new FdclRuntime();
                runtime.Show(_doc, null, (key, evt) =>
                {
                    Dispatcher.Invoke(() => Log("事件: " + key + " → " + evt));
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show("运行错误: " + ex.Message);
            }
        }

        private void Log(string msg)
        {
            _codeView.AppendText("\n[运行] " + msg + "\n");
        }
    }

    /// <summary>
    /// FdclControl 属性适配器：让 PropertyGrid 能编辑 FdclControl 的属性。
    /// </summary>
    public sealed class FdclControlAdapter
    {
        private readonly FdclControl _ctrl;

        public FdclControlAdapter(FdclControl ctrl) { _ctrl = ctrl; }

        public string Key
        {
            get => _ctrl.Key;
            set => _ctrl.Key = value ?? string.Empty;
        }

        public string Name
        {
            get => _ctrl.Name;
            set => _ctrl.Name = value ?? string.Empty;
        }

        public FdclControlType Type => _ctrl.Type;

        public string Content
        {
            get => _ctrl.GetText("Content") ?? _ctrl.GetText("label") ?? string.Empty;
            set => _ctrl.Set("Content", value);
        }

        public double Width
        {
            get => _ctrl.GetValue("Width", 0.0);
            set => _ctrl.Set("Width", value);
        }

        public double Height
        {
            get => _ctrl.GetValue("Height", 0.0);
            set => _ctrl.Set("Height", value);
        }

        public string Background
        {
            get => _ctrl.GetText("Background") ?? string.Empty;
            set => _ctrl.Set("Background", value);
        }

        public string Foreground
        {
            get => _ctrl.GetText("Foreground") ?? string.Empty;
            set => _ctrl.Set("Foreground", value);
        }

        public bool IsEnabled
        {
            get => _ctrl.GetValue("IsEnabled", true);
            set => _ctrl.Set("IsEnabled", value);
        }

        public bool Visible
        {
            get => _ctrl.GetValue("Visible", true);
            set => _ctrl.Set("Visible", value);
        }

        public string Margin
        {
            get => _ctrl.GetText("Margin") ?? "0";
            set => _ctrl.Set("Margin", value);
        }

        public double FontSize
        {
            get => _ctrl.GetValue("FontSize", 0.0);
            set => _ctrl.Set("FontSize", value);
        }

        public override string ToString() => _ctrl.DisplayName;
    }
}
