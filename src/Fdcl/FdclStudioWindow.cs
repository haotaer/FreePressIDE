using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// Fdcl 界面设计器（Studio 版）：可搜索工具箱 + WYSIWYG 画布 + 分类属性编辑器 +
    /// 大纲 / 校验 + 可编辑源码，支持打开已有 .fdcl/.odcl/.dcl/.lsp、撤销重做、预览运行。
    /// 与旧的 FdclDesignerWindow 并存，逐步替换。
    /// </summary>
    public sealed class FdclStudioWindow : Window
    {
        private FdclDocument _doc = new FdclDocument();
        private FdclControl _root;
        private FdclControl _selected;
        private string _filePath;
        private bool _dirty;
        private bool _suppressTree;

        private readonly List<string> _undo = new List<string>();
        private readonly List<string> _redo = new List<string>();
        private const int MaxUndo = 60;

        private TextBox _toolSearch;
        private ListBox _toolList;
        private TreeView _outline;
        private StackPanel _propHost;
        private TabControl _rightTabs;
        private TabControl _bottomTabs;
        private TextBox _codeBox;
        private ListBox _problemList;
        private TextBox _runLog;
        private TextBlock _statusText;
        private ContentControl _previewHost;
        private Grid _previewGrid;
        private Canvas _overlay;
        private Border _selectionBox;

        // 拖放：工具箱 → 画布（新增），画布上拖动已有控件（改位置）
        private const string ToolboxDragFormat = "FreePressIde.FdclCatalogEntry";
        private Point _toolboxDragStart;
        private FdclControlCatalog.CatalogEntry _toolboxDragEntry;
        private FdclControl _dragControl;
        private FrameworkElement _dragElement;
        private Point _dragStartPoint;
        private double _dragStartX;
        private double _dragStartY;
        private bool _dragMoved;

        public FdclStudioWindow()
        {
            Title = "Fdcl 界面设计器";
            Width = 1260;
            Height = 830;
            MinWidth = 900;
            MinHeight = 580;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            SetResourceReference(BackgroundProperty, "IdeBackgroundBrush");
            SetResourceReference(ForegroundProperty, "IdeForegroundBrush");
            NewDocumentCore();
            BuildUi();
            RefreshAll();
            SelectFirst();
        }

        public string FilePath => _filePath;

        public void LoadDocument(FdclDocument doc, string filePath)
        {
            if (doc != null && doc.Dialogs.Count > 0)
            {
                _doc = doc;
                _root = doc.Dialogs[0];
                _filePath = filePath;
            }
            else
            {
                NewDocumentCore();
            }
            _dirty = false;
            _undo.Clear();
            _redo.Clear();
            RefreshAll();
            SelectFirst();
            UpdateTitle();
        }

        private void NewDocumentCore()
        {
            _doc = new FdclDocument();
            _root = new FdclControl(FdclControlType.Dialog) { Name = "MainDialog", Key = "main" };
            _root.Set("Title", "新对话框");
            _root.Set("Width", 480.0);
            _root.Set("Height", 340.0);
            _doc.Dialogs.Add(_root);
            _selected = null;
        }

        // ==================================================================
        // 界面骨架
        // ==================================================================

        private void BuildUi()
        {
            var root = new DockPanel { LastChildFill = true };
            root.Children.Add(BuildToolbar());
            root.Children.Add(BuildStatusBar());
            var right = BuildRightPanel();
            DockPanel.SetDock(right, Dock.Right);
            root.Children.Add(right);
            var left = BuildToolbox();
            DockPanel.SetDock(left, Dock.Left);
            root.Children.Add(left);
            root.Children.Add(BuildCenter());
            Content = root;
            PreviewKeyDown += OnWindowKeyDown;
            Closing += OnClosing;
        }

        private UIElement BuildToolbar()
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 4, 6, 4) };
            bar.Children.Add(ToolButton("新建", "新建文档 (Ctrl+N)", () => NewDocument(true)));
            bar.Children.Add(ToolButton("打开", "打开 .fdcl / .odcl / .dcl / .lsp", OpenFile));
            bar.Children.Add(ToolButton("保存", "保存 (Ctrl+S)", SaveFile));
            bar.Children.Add(ToolButton("另存为", "另存为 .fdcl", SaveFileAs));
            bar.Children.Add(ToolSeparator());
            bar.Children.Add(ToolButton("撤销", "撤销 (Ctrl+Z)", Undo));
            bar.Children.Add(ToolButton("重做", "重做 (Ctrl+Y)", Redo));
            bar.Children.Add(ToolSeparator());
            bar.Children.Add(ToolButton("复制", "复制选中控件 (Ctrl+D)", DuplicateSelected));
            bar.Children.Add(ToolButton("删除", "删除选中控件 (Delete)", DeleteSelected));
            bar.Children.Add(ToolSeparator());
            bar.Children.Add(ToolButton("校验", "检查重复键 / 缺键 / 非法数值 / 重叠", ValidateAndShow));
            var preview = ToolButton("▶ 预览运行", "用 Fdcl 运行时弹出当前对话框 (Ctrl+Enter)", PreviewRun);
            preview.FontWeight = FontWeights.SemiBold;
            bar.Children.Add(preview);

            var border = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(2, 0, 2, 0) };
            border.SetResourceReference(Border.BorderBrushProperty, "IdeBorderBrush");
            border.SetResourceReference(Border.BackgroundProperty, "IdePanelBrush");
            border.Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = bar
            };
            DockPanel.SetDock(border, Dock.Top);
            return border;
        }

        private Button ToolButton(string text, string tip, Action action)
        {
            var b = new Button
            {
                Content = text,
                ToolTip = tip,
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 4, 0),
                MinHeight = 28
            };
            b.SetResourceReference(BackgroundProperty, "IdeButtonBrush");
            b.SetResourceReference(ForegroundProperty, "IdeForegroundBrush");
            b.Click += (s, e) => action();
            return b;
        }

        private static FrameworkElement ToolSeparator()
        {
            return new Separator { Margin = new Thickness(4, 2, 8, 2), Width = 1 };
        }

        private UIElement BuildStatusBar()
        {
            var border = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(8, 3, 8, 3) };
            border.SetResourceReference(Border.BorderBrushProperty, "IdeBorderBrush");
            border.SetResourceReference(Border.BackgroundProperty, "IdeSectionBrush");
            _statusText = new TextBlock { Text = "就绪", FontSize = 12, Opacity = 0.85 };
            _statusText.SetResourceReference(TextBlock.ForegroundProperty, "IdeForegroundBrush");
            border.Child = _statusText;
            DockPanel.SetDock(border, Dock.Bottom);
            return border;
        }

        private UIElement BuildToolbox()
        {
            var panel = new DockPanel { Width = 226 };
            _toolSearch = new TextBox
            {
                Margin = new Thickness(6, 6, 6, 4),
                Padding = new Thickness(6, 4, 6, 4),
                ToolTip = "输入中文名 / 类型名过滤控件"
            };
            _toolSearch.TextChanged += (s, e) => RefreshToolbox();
            DockPanel.SetDock(_toolSearch, Dock.Top);
            panel.Children.Add(_toolSearch);

            var hint = new TextBlock
            {
                Text = "双击添加到选中容器",
                FontSize = 11,
                Opacity = 0.6,
                Margin = new Thickness(8, 0, 8, 4)
            };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "IdeForegroundBrush");
            DockPanel.SetDock(hint, Dock.Top);
            panel.Children.Add(hint);

            _toolList = new ListBox
            {
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            _toolList.SetResourceReference(ForegroundProperty, "IdePanelTextBrush");
            _toolList.MouseDoubleClick += (s, e) => AddSelectedToolboxEntry();
            // 拖到画布上添加：按下记起点，移动超阈值才发起 DoDragDrop（否则单纯点选也会被当成拖）
            _toolList.PreviewMouseLeftButtonDown += ToolList_PreviewMouseLeftButtonDown;
            _toolList.PreviewMouseMove += ToolList_PreviewMouseMove;
            panel.Children.Add(_toolList);

            var border = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Child = panel };
            border.SetResourceReference(Border.BorderBrushProperty, "IdeBorderBrush");
            border.SetResourceReference(Border.BackgroundProperty, "IdePanelBrush");
            RefreshToolbox();
            return border;
        }

        private void RefreshToolbox()
        {
            if (_toolList == null) return;
            string q = _toolSearch?.Text?.Trim() ?? string.Empty;
            _toolList.Items.Clear();
            foreach (string cat in FdclControlCatalog.Categories.Where(c => c != "全部"))
            {
                List<FdclControlCatalog.CatalogEntry> entries = FdclControlCatalog.ByCategory(cat);
                if (q.Length > 0)
                {
                    entries = entries.Where(en =>
                        en.DisplayName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        en.Type.ToString().IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        en.Category.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                }
                if (entries.Count == 0) continue;

                var head = new TextBlock
                {
                    Text = cat,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 12,
                    Margin = new Thickness(4, 8, 4, 2),
                    Opacity = 0.8
                };
                head.SetResourceReference(TextBlock.ForegroundProperty, "IdeForegroundBrush");
                var headItem = new ListBoxItem { Content = head, IsHitTestVisible = false };
                _toolList.Items.Add(headItem);

                foreach (FdclControlCatalog.CatalogEntry en in entries)
                {
                    var name = new TextBlock { Text = en.DisplayName, FontSize = 12 };
                    var desc = new TextBlock
                    {
                        Text = en.Description ?? en.Type.ToString(),
                        FontSize = 10,
                        Opacity = 0.55,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    };
                    desc.SetResourceReference(TextBlock.ForegroundProperty, "IdePanelTextBrush");
                    var stack = new StackPanel();
                    stack.Children.Add(name);
                    stack.Children.Add(desc);
                    var item = new ListBoxItem
                    {
                        Content = stack,
                        Tag = en,
                        Padding = new Thickness(4, 2, 4, 2),
                        ToolTip = en.DisplayName + " · " + en.Category + (en.IsContainer ? " · 容器" : string.Empty)
                    };
                    _toolList.Items.Add(item);
                }
            }
        }

        private UIElement BuildRightPanel()
        {
            _rightTabs = new TabControl { Width = 330, BorderThickness = new Thickness(1, 0, 0, 0) };
            _rightTabs.SetResourceReference(BackgroundProperty, "IdePanelBrush");
            _rightTabs.SetResourceReference(ForegroundProperty, "IdeForegroundBrush");

            var propsTab = new TabItem { Header = "属性" };
            _propHost = new StackPanel { Margin = new Thickness(4) };
            propsTab.Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _propHost
            };
            _rightTabs.Items.Add(propsTab);

            var outlineTab = new TabItem { Header = "大纲" };
            _outline = new TreeView { BorderThickness = new Thickness(0), Background = Brushes.Transparent, Margin = new Thickness(2) };
            _outline.SetResourceReference(ForegroundProperty, "IdePanelTextBrush");
            _outline.SelectedItemChanged += (s, e) => OnOutlineSelected();
            outlineTab.Content = _outline;
            _rightTabs.Items.Add(outlineTab);

            var problemTab = new TabItem { Header = "校验" };
            _problemList = new ListBox
            {
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                FontFamily = new FontFamily("Consolas")
            };
            _problemList.SetResourceReference(ForegroundProperty, "IdePanelTextBrush");
            _problemList.MouseDoubleClick += (s, e) => SelectProblemTarget();
            problemTab.Content = _problemList;
            _rightTabs.Items.Add(problemTab);
            return _rightTabs;
        }

        private UIElement BuildCenter()
        {
            var center = new Grid();
            center.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            center.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) });
            center.RowDefinitions.Add(new RowDefinition { Height = new GridLength(220), MinHeight = 90 });

            _previewHost = new ContentControl
            {
                Margin = new Thickness(8),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                AllowDrop = true
            };
            // 工具箱拖进来的落点就是控件的新坐标
            _previewHost.DragOver += (s, e) =>
            {
                e.Effects = e.Data.GetDataPresent(ToolboxDragFormat)
                    ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            _previewHost.Drop += PreviewHost_Drop;
            center.Children.Add(_previewHost);
            Grid.SetRow(_previewHost, 0);

            var splitter = new GridSplitter { Height = 5, HorizontalAlignment = HorizontalAlignment.Stretch };
            splitter.SetResourceReference(BackgroundProperty, "IdeBorderBrush");
            center.Children.Add(splitter);
            Grid.SetRow(splitter, 1);

            var bottom = BuildBottomPanel();
            center.Children.Add(bottom);
            Grid.SetRow(bottom, 2);
            return center;
        }

        private UIElement BuildBottomPanel()
        {
            _bottomTabs = new TabControl { BorderThickness = new Thickness(0, 1, 0, 0) };

            var srcTab = new TabItem { Header = "源码 (.fdcl JSON)" };
            var srcGrid = new DockPanel();
            var srcBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 3, 4, 3) };
            srcBar.Children.Add(ToolButton("应用到设计器", "把下面的 JSON 解析回设计器", ApplyCode));
            srcBar.Children.Add(ToolButton("从设计器刷新", "丢弃编辑，重新生成 JSON", RefreshCode));
            DockPanel.SetDock(srcBar, Dock.Top);
            srcGrid.Children.Add(srcBar);
            _codeBox = new TextBox
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                AcceptsReturn = true,
                AcceptsTab = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                TextWrapping = TextWrapping.NoWrap,
                Padding = new Thickness(6)
            };
            _codeBox.SetResourceReference(BackgroundProperty, "IdeInputBrush");
            _codeBox.SetResourceReference(ForegroundProperty, "IdeForegroundBrush");
            srcGrid.Children.Add(_codeBox);
            srcTab.Content = srcGrid;
            _bottomTabs.Items.Add(srcTab);

            var logTab = new TabItem { Header = "运行日志" };
            _runLog = new TextBox
            {
                IsReadOnly = true,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(6),
                Text = "预览运行输出会写在这里。" + Environment.NewLine
            };
            _runLog.SetResourceReference(BackgroundProperty, "IdeInputBrush");
            _runLog.SetResourceReference(ForegroundProperty, "IdeForegroundBrush");
            logTab.Content = _runLog;
            _bottomTabs.Items.Add(logTab);
            return _bottomTabs;
        }

        // ==================================================================
        // 刷新 / 选中
        // ==================================================================

        private void RefreshAll()
        {
            RefreshDesign();
            RefreshOutline();
            RefreshProperties();
            RefreshCode();
            Validate();
            UpdateStatus("已刷新");
        }

        private void SelectFirst()
        {
            if (_root != null && _root.Children.Count > 0) Select(_root.Children[0]);
            else Select(_root);
        }

        private void Select(FdclControl ctrl, bool syncOutline = true)
        {
            _selected = ctrl;
            RefreshProperties();
            UpdateSelectionBox();
            if (syncOutline && _outline != null && ctrl != null)
            {
                _suppressTree = true;
                TreeViewItem node = FindOutlineNode(_outline.Items, ctrl);
                if (node != null) { node.IsSelected = true; node.BringIntoView(); }
                _suppressTree = false;
            }
        }

        private static TreeViewItem FindOutlineNode(ItemCollection items, FdclControl target)
        {
            foreach (object o in items)
            {
                TreeViewItem node = o as TreeViewItem;
                if (node == null) continue;
                if (ReferenceEquals(node.Tag, target)) return node;
                TreeViewItem nested = FindOutlineNode(node.Items, target);
                if (nested != null) return nested;
            }
            return null;
        }

        private void RefreshDesign()
        {
            if (_previewHost == null || _root == null) return;

            var content = FdclRenderer.Render(_root, new FdclRenderOptions { Interactive = false, UseHandyControl = true });
            if (content == null)
            {
                _previewHost.Content = new TextBlock { Text = "（没有可预览的对话框）" };
                return;
            }
            // 画布底色用面板色，对话框本身白色并描边 —— 否则白底 + 白对话框看不出边界，
            // 用户会以为"中间什么都没有"（其实是有个 480x340 的空对话框）。
            var surface = new Grid { AllowDrop = true };
            surface.SetResourceReference(BackgroundProperty, "IdePanelBrush");

            var frame = new Border
            {
                Background = Brushes.White,
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(16),
                Child = content
            };
            frame.SetResourceReference(Border.BorderBrushProperty, "IdeBorderBrush");
            surface.Children.Add(frame);

            _overlay = new Canvas { IsHitTestVisible = false };
            _selectionBox = new Border
            {
                BorderThickness = new Thickness(1.5),
                BorderBrush = Brushes.DodgerBlue,
                Background = new SolidColorBrush(Color.FromArgb(16, 30, 144, 255)),
                Visibility = Visibility.Collapsed
            };
            _overlay.Children.Add(_selectionBox);
            surface.Children.Add(_overlay);

            // 点选 + 拖动改位置：全部挂在 surface 上（隧道阶段），
            // 既保证点到控件就一定选中，也避免点击被控件自己吃掉（TextBox 输入、Button 触发）。
            surface.PreviewMouseLeftButtonDown += (s, e) =>
            {
                FdclControl ctrl = FindControlFromSource(e.OriginalSource as DependencyObject);
                if (ctrl != null)
                {
                    Select(ctrl);
                    if (_rightTabs != null) _rightTabs.SelectedIndex = 0;
                    if (!ReferenceEquals(ctrl, _root))
                    {
                        BeginDrag(ctrl, e.GetPosition(surface));
                    }
                }
                else
                {
                    Select(_root);
                }
                e.Handled = true;
            };
            surface.PreviewMouseMove += (s, e) => DragMove(e.GetPosition(surface));
            surface.PreviewMouseLeftButtonUp += (s, e) => EndDrag();
            surface.DragOver += (s, e) =>
            {
                e.Effects = e.Data.GetDataPresent(ToolboxDragFormat)
                    ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            surface.Drop += PreviewHost_Drop;

            _previewGrid = surface;
            _previewHost.Content = surface;
            Dispatcher.BeginInvoke(new Action(UpdateSelectionBox), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // ------------------------------------------------------------------
        // 画布上拖动已有控件（模型里存 X/Y）
        // ------------------------------------------------------------------

        private void BeginDrag(FdclControl ctrl, Point start)
        {
            _dragControl = ctrl;
            _dragElement = FindRenderedElement(ctrl);
            if (_dragElement == null)
            {
                _dragControl = null;
                return;
            }
            _dragStartPoint = start;
            _dragMoved = false;
            _dragStartX = canvasLeft(_dragElement, ctrl, "X");
            _dragStartY = canvasLeft(_dragElement, ctrl, "Y");
            _previewGrid.CaptureMouse();
        }

        private static double canvasLeft(FrameworkElement element, FdclControl ctrl, string prop)
        {
            double value = prop == "X" ? Canvas.GetLeft(element) : Canvas.GetTop(element);
            if (double.IsNaN(value))
            {
                value = ctrl.GetValue(prop, 0.0);
            }
            return value;
        }

        private void DragMove(Point now)
        {
            if (_dragControl == null || _dragElement == null)
            {
                return;
            }
            double dx = now.X - _dragStartPoint.X;
            double dy = now.Y - _dragStartPoint.Y;
            if (!_dragMoved
                && Math.Abs(dx) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(dy) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }
            if (!_dragMoved)
            {
                _dragMoved = true;
                // 拖动前的一张快照，撤销时才能回到原位
                PushUndo();
            }
            double x = Math.Max(0, Math.Round((_dragStartX + dx) / 4) * 4);
            double y = Math.Max(0, Math.Round((_dragStartY + dy) / 4) * 4);
            Canvas.SetLeft(_dragElement, x);
            Canvas.SetTop(_dragElement, y);
            UpdateSelectionBox();
        }

        private void EndDrag()
        {
            if (_dragControl == null)
            {
                return;
            }
            FdclControl ctrl = _dragControl;
            FrameworkElement element = _dragElement;
            bool moved = _dragMoved;
            _dragControl = null;
            _dragElement = null;
            _dragMoved = false;
            if (_previewGrid != null && _previewGrid.IsMouseCaptured)
            {
                _previewGrid.ReleaseMouseCapture();
            }
            if (!moved || ctrl == null || element == null)
            {
                return;
            }
            double x = Math.Round(Canvas.GetLeft(element) / 4) * 4;
            double y = Math.Round(Canvas.GetTop(element) / 4) * 4;
            ctrl.Set("X", x);
            ctrl.Set("Y", y);
            _selected = ctrl;
            _dirty = true;
            RefreshDesign();
            RefreshProperties();
            RefreshCode();
            UpdateTitle();
            UpdateSelectionBox();
            UpdateStatus(ctrl.DisplayName + " 移到 (" + x + ", " + y + ")");
        }

        private static FdclControl FindControlFromSource(DependencyObject node)
        {
            while (node != null)
            {
                FdclControl ctrl = FdclRenderer.GetDesignerControl(node);
                if (ctrl != null) return ctrl;
                node = VisualTreeHelper.GetParent(node);
            }
            return null;
        }

        private FrameworkElement FindRenderedElement(FdclControl target)
        {
            if (_previewGrid == null) return null;
            return FindElementIn(_previewGrid, target);
        }

        private static FrameworkElement FindElementIn(DependencyObject root, FdclControl target)
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                if (child is FrameworkElement fe && ReferenceEquals(FdclRenderer.GetDesignerControl(fe), target))
                    return fe;
                FrameworkElement nested = FindElementIn(child, target);
                if (nested != null) return nested;
            }
            return null;
        }

        private void UpdateSelectionBox()
        {
            if (_selectionBox == null || _overlay == null) return;
            if (_selected == null) { _selectionBox.Visibility = Visibility.Collapsed; return; }
            if (ReferenceEquals(_selected, _root))
            {
                _selectionBox.Visibility = Visibility.Collapsed;
                return;
            }
            FrameworkElement el = FindRenderedElement(_selected);
            if (el == null) { _selectionBox.Visibility = Visibility.Collapsed; return; }
            el.UpdateLayout();
            Point origin = el.TranslatePoint(new Point(0, 0), _overlay);
            _selectionBox.Visibility = Visibility.Visible;
            _selectionBox.Margin = new Thickness(origin.X - 1, origin.Y - 1, 0, 0);
            _selectionBox.Width = Math.Max(4, el.ActualWidth + 2);
            _selectionBox.Height = Math.Max(4, el.ActualHeight + 2);
        }

        private void RefreshOutline()
        {
            if (_outline == null) return;
            _suppressTree = true;
            _outline.Items.Clear();
            if (_root != null) _outline.Items.Add(BuildOutlineNode(_root));
            if (_outline.Items.Count > 0) ((TreeViewItem)_outline.Items[0]).IsExpanded = true;
            _suppressTree = false;
        }

        private TreeViewItem BuildOutlineNode(FdclControl ctrl)
        {
            var item = new TreeViewItem { Header = ctrl.DisplayName, Tag = ctrl, IsExpanded = true };
            foreach (FdclControl c in ctrl.Children) item.Items.Add(BuildOutlineNode(c));
            return item;
        }

        private void OnOutlineSelected()
        {
            if (_suppressTree) return;
            var item = _outline.SelectedItem as TreeViewItem;
            var ctrl = item?.Tag as FdclControl;
            if (ctrl != null)
            {
                _selected = ctrl;
                RefreshProperties();
                UpdateSelectionBox();
                if (_rightTabs != null) _rightTabs.SelectedIndex = 0;
            }
        }

        // ==================================================================
        // 分类属性编辑器（类型感知）
        // ==================================================================

        private void RefreshProperties()
        {
            if (_propHost == null) return;
            _propHost.Children.Clear();
            if (_selected == null)
            {
                _propHost.Children.Add(DimText("在画布或大纲里选中一个控件，这里会列出它的全部属性。"));
                return;
            }

            var head = new TextBlock
            {
                Text = _selected.DisplayName,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 2, 2, 0)
            };
            head.SetResourceReference(TextBlock.ForegroundProperty, "IdeForegroundBrush");
            _propHost.Children.Add(head);

            var sub = new TextBlock
            {
                Text = _selected.Type + (_selected.IsContainer ? " · 容器" : string.Empty),
                FontSize = 11,
                Opacity = 0.6,
                Margin = new Thickness(2, 0, 2, 6)
            };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "IdeForegroundBrush");
            _propHost.Children.Add(sub);

            AddPropRow("键名 (Key)", MakeTextEditor(_selected.Key, v =>
            {
                PushUndo();
                _selected.Key = v ?? string.Empty;
                AfterEdit("键名已更新", true);
            }));
            AddPropRow("名称 (Name)", MakeTextEditor(_selected.Name, v =>
            {
                PushUndo();
                _selected.Name = v ?? string.Empty;
                AfterEdit("名称已更新", true);
            }));

            // 位置：Dialog 现在按 Canvas 渲染，X/Y 就是真实落点，这里必须能改
            if (!ReferenceEquals(_selected, _root))
            {
                AddPropRow("位置 X", MakeNumberEditor(_selected.GetValue("X", 0.0), v =>
                {
                    PushUndo();
                    _selected.Set("X", v);
                    AfterEdit("X = " + v, false);
                }));
                AddPropRow("位置 Y", MakeNumberEditor(_selected.GetValue("Y", 0.0), v =>
                {
                    PushUndo();
                    _selected.Set("Y", v);
                    AfterEdit("Y = " + v, false);
                }));
                AddPropRow("宽 × 高", MakeSizePairEditor());
            }

            string lastCategory = null;
            foreach (FdclProperty p in _selected.Properties.ToList())
            {
                string cat = p.Category ?? "常用";
                if (cat != lastCategory)
                {
                    lastCategory = cat;
                    var header = new TextBlock
                    {
                        Text = cat,
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(2, 10, 2, 3),
                        Opacity = 0.75
                    };
                    header.SetResourceReference(TextBlock.ForegroundProperty, "IdeAccentBrush");
                    _propHost.Children.Add(header);
                }
                AddPropertyEditor(p);
            }

            AddPropRow("添加属性", BuildAddPropertyRow());
        }

        private void AddPropertyEditor(FdclProperty p)
        {
            string label = FdclPropertyCatalog.AttrNames.ContainsKey(p.Name)
                ? FdclPropertyCatalog.AttrNames[p.Name]
                : p.Name;

            UIElement editor;
            string lower = p.Name.ToLowerInvariant();
            if (p.Value is bool)
            {
                editor = MakeBoolEditor((bool)p.Value, v =>
                {
                    PushUndo();
                    p.Value = v;
                    AfterEdit(p.Name + " = " + (v ? "true" : "false"), true);
                });
            }
            else if (p.Value is double || p.Value is int || p.Value is float)
            {
                editor = MakeNumberEditor(Convert.ToDouble(p.Value), v =>
                {
                    PushUndo();
                    p.Value = v;
                    AfterEdit(p.Name + " = " + v, false);
                });
            }
            else if (lower == "horizontalalignment" || lower == "verticalalignment" || lower == "orientation")
            {
                string[] options = lower == "orientation"
                    ? new[] { "Horizontal", "Vertical" }
                    : new[] { "Left", "Center", "Right", "Top", "Bottom", "Stretch" };
                editor = MakeEnumEditor(p.StringValue, options, v =>
                {
                    PushUndo();
                    p.Value = v;
                    AfterEdit(p.Name + " = " + v, true);
                });
            }
            else
            {
                editor = MakeTextEditor(p.StringValue, v =>
                {
                    PushUndo();
                    p.Value = v;
                    AfterEdit(p.Name + " 已更新", true);
                });
            }

            var remove = new Button
            {
                Content = "×",
                Width = 22,
                Height = 22,
                Margin = new Thickness(4, 0, 0, 0),
                Padding = new Thickness(0),
                ToolTip = "删除这个属性"
            };
            remove.SetResourceReference(BackgroundProperty, "IdeButtonBrush");
            remove.Click += (s, e) =>
            {
                PushUndo();
                _selected.Properties.Remove(p);
                RefreshProperties();
                AfterEdit("删除属性 " + p.Name, true);
            };

            var wrap = new DockPanel();
            DockPanel.SetDock(remove, Dock.Right);
            wrap.Children.Add(remove);
            wrap.Children.Add(editor);
            AddPropRow(label, wrap);
        }

        private void AddPropRow(string label, UIElement editor)
        {
            var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var tb = new TextBlock
            {
                Text = label,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = label,
                Margin = new Thickness(2, 0, 4, 0)
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "IdePanelTextBrush");
            row.Children.Add(tb);
            row.Children.Add(editor);
            Grid.SetColumn(editor, 1);
            _propHost.Children.Add(row);
        }

        private static TextBlock DimText(string text)
        {
            var tb = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.65, Margin = new Thickness(4), FontSize = 12 };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "IdeForegroundBrush");
            return tb;
        }

        private TextBox MakeTextEditor(string value, Action<string> commit)
        {
            var box = new TextBox { Text = value ?? string.Empty, Padding = new Thickness(4, 2, 4, 2), MinHeight = 24 };
            box.SetResourceReference(BackgroundProperty, "IdeInputBrush");
            box.SetResourceReference(ForegroundProperty, "IdeForegroundBrush");
            box.LostFocus += (s, e) => commit(box.Text);
            box.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { commit(box.Text); e.Handled = true; }
            };
            return box;
        }

        /// <summary>宽 × 高 两个数字框并排，改一个就生效。</summary>
        private UIElement MakeSizePairEditor()
        {
            var panel = new DockPanel();
            var width = MakeNumberEditor(_selected.GetValue("Width", 0.0), v =>
            {
                PushUndo();
                _selected.Set("Width", v);
                AfterEdit("宽 = " + v, false);
            });
            width.Width = 64;
            var height = MakeNumberEditor(_selected.GetValue("Height", 0.0), v =>
            {
                PushUndo();
                _selected.Set("Height", v);
                AfterEdit("高 = " + v, false);
            });
            height.Width = 64;
            var times = new TextBlock
            {
                Text = " × ",
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.7
            };
            times.SetResourceReference(TextBlock.ForegroundProperty, "IdeForegroundBrush");
            panel.Children.Add(width);
            panel.Children.Add(times);
            panel.Children.Add(height);
            return panel;
        }

        private TextBox MakeNumberEditor(double value, Action<double> commit)
        {
            var box = MakeTextEditor(value.ToString("0.##"), text =>
            {
                if (double.TryParse(text, out double v)) commit(v);
                else UpdateStatus("不是合法数字：" + text);
            });
            box.ToolTip = "只接受数字";
            return box;
        }

        private CheckBox MakeBoolEditor(bool value, Action<bool> commit)
        {
            var box = new CheckBox { IsChecked = value, VerticalAlignment = VerticalAlignment.Center };
            box.Click += (s, e) => commit(box.IsChecked == true);
            return box;
        }

        private ComboBox MakeEnumEditor(string value, string[] options, Action<string> commit)
        {
            var box = new ComboBox { MinHeight = 24 };
            foreach (string o in options) box.Items.Add(o);
            box.SelectedItem = options.FirstOrDefault(o => string.Equals(o, value, StringComparison.OrdinalIgnoreCase)) ?? options[0];
            box.SelectionChanged += (s, e) =>
            {
                if (box.SelectedItem != null) commit(box.SelectedItem.ToString());
            };
            return box;
        }

        private UIElement BuildAddPropertyRow()
        {
            var panel = new DockPanel();
            var combo = new ComboBox { MinHeight = 24 };
            combo.SetResourceReference(BackgroundProperty, "IdeInputBrush");
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_selected != null)
            {
                foreach (FdclProperty p in _selected.Properties) used.Add(p.Name);
            }
            foreach (string name in FdclPropertyCatalog.AttrNames.Keys.OrderBy(k => k))
            {
                if (!used.Contains(name)) combo.Items.Add(name);
            }
            if (combo.Items.Count > 0) combo.SelectedIndex = 0;

            var add = new Button
            {
                Content = "＋",
                Width = 26,
                Height = 24,
                Margin = new Thickness(4, 0, 0, 0),
                Padding = new Thickness(0),
                ToolTip = "添加这个属性"
            };
            add.SetResourceReference(BackgroundProperty, "IdeButtonBrush");
            add.Click += (s, e) =>
            {
                if (_selected == null || combo.SelectedItem == null) return;
                string name = combo.SelectedItem.ToString();
                if (_selected.Get(name) != null)
                {
                    UpdateStatus("属性已存在：" + name);
                    return;
                }
                PushUndo();
                _selected.Set(name, DefaultValueFor(name));
                RefreshProperties();
                AfterEdit("已添加属性 " + name, false);
            };
            DockPanel.SetDock(add, Dock.Right);
            panel.Children.Add(add);
            panel.Children.Add(combo);
            return panel;
        }

        private static object DefaultValueFor(string name)
        {
            string lower = name.ToLowerInvariant();
            if (lower.Contains("width") || lower.Contains("height") || lower.Contains("size") ||
                lower.Contains("thickness") || lower.Contains("spacing") || lower.Contains("radius") ||
                lower == "opacity" || lower.Contains("limit"))
                return 100.0;
            if (lower.Contains("bold") || lower.Contains("italic") || lower.Contains("underline") ||
                lower.Contains("strikeout") || lower == "enabled" || lower == "visible")
                return false;
            return string.Empty;
        }

        // ==================================================================
        // 编辑动作 / 撤销重做
        // ==================================================================

        private void PushUndo()
        {
            try
            {
                string snap = FdclSerializer.Serialize(_doc);
                if (_undo.Count > 0 && string.Equals(_undo[_undo.Count - 1], snap, StringComparison.Ordinal))
                    return;
                _undo.Add(snap);
                if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
                _redo.Clear();
            }
            catch { }
        }

        private void Undo()
        {
            if (_undo.Count == 0) { UpdateStatus("没有可撤销的操作"); return; }
            string current = Snapshot();
            string snap = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            if (current != null) _redo.Add(current);
            RestoreSnapshot(snap, "已撤销");
        }

        private void Redo()
        {
            if (_redo.Count == 0) { UpdateStatus("没有可重做的操作"); return; }
            string current = Snapshot();
            string snap = _redo[_redo.Count - 1];
            _redo.RemoveAt(_redo.Count - 1);
            if (current != null) _undo.Add(current);
            RestoreSnapshot(snap, "已重做");
        }

        private string Snapshot()
        {
            try { return FdclSerializer.Serialize(_doc); }
            catch { return null; }
        }

        private void RestoreSnapshot(string json, string message)
        {
            FdclDocument doc = FdclSerializer.Deserialize(json);
            if (doc.Dialogs.Count == 0) { UpdateStatus("快照无效，已忽略"); return; }
            doc.SourcePath = _filePath;
            _doc = doc;
            _root = doc.Dialogs[0];
            _selected = null;
            _dirty = true;
            RefreshAll();
            SelectFirst();
            UpdateTitle();
            UpdateStatus(message);
        }

        private void AfterEdit(string message, bool structural)
        {
            _dirty = true;
            UpdateTitle();
            RefreshDesign();
            if (structural) RefreshOutline();
            RefreshCode();
            UpdateSelectionBox();
            UpdateStatus(message);
        }

        // ==================================================================
        // 源码面板
        // ==================================================================

        private void RefreshCode()
        {
            if (_codeBox == null) return;
            if (_codeBox.IsKeyboardFocusWithin) return;
            _codeBox.Text = FdclSerializer.Serialize(_doc);
        }

        private void ApplyCode()
        {
            if (_codeBox == null) return;
            FdclDocument doc = FdclSerializer.Deserialize(_codeBox.Text ?? string.Empty);
            if (doc.Dialogs.Count == 0)
            {
                MessageBox.Show(this, "JSON 里没有 dialog 定义，无法应用。", "Fdcl",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                UpdateStatus("源码解析失败：没有 dialog");
                return;
            }
            PushUndo();
            doc.SourcePath = _filePath;
            _doc = doc;
            _root = doc.Dialogs[0];
            _selected = null;
            _dirty = true;
            RefreshAll();
            SelectFirst();
            UpdateTitle();
            UpdateStatus("已从源码应用到设计器");
        }

        // ==================================================================
        // 工具箱添加 / 复制 / 删除
        // ==================================================================

        // ------------------------------------------------------------------
        // 工具箱 → 画布 拖放
        // ------------------------------------------------------------------

        private void ToolList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _toolboxDragStart = e.GetPosition(_toolList);
            var item = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
            _toolboxDragEntry = item != null ? item.Tag as FdclControlCatalog.CatalogEntry : null;
        }

        private void ToolList_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _toolboxDragEntry == null)
            {
                return;
            }
            Point now = e.GetPosition(_toolList);
            if (Math.Abs(now.X - _toolboxDragStart.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(now.Y - _toolboxDragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }
            FdclControlCatalog.CatalogEntry entry = _toolboxDragEntry;
            _toolboxDragEntry = null;
            var data = new DataObject();
            data.SetData(ToolboxDragFormat, entry.Type.ToString());
            try
            {
                DragDrop.DoDragDrop(_toolList, data, DragDropEffects.Copy);
            }
            catch
            {
                // 拖放被系统取消（例如按了 Esc）就当没发生
            }
        }

        private static T FindAncestor<T>(DependencyObject node) where T : DependencyObject
        {
            while (node != null)
            {
                var typed = node as T;
                if (typed != null) return typed;
                node = node is Visual || node is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(node)
                    : LogicalTreeHelper.GetParent(node);
            }
            return null;
        }

        /// <summary>把工具箱拖到画布上：按落点算出 X/Y 再添加。</summary>
        private void PreviewHost_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(ToolboxDragFormat)) return;
            string typeName = e.Data.GetData(ToolboxDragFormat) as string;
            FrameworkElement dialogElement = FindRenderedElement(_root);
            Point drop;
            try
            {
                drop = dialogElement != null
                    ? e.GetPosition(dialogElement)
                    : e.GetPosition(_previewHost);
            }
            catch
            {
                drop = new Point(12, 12);
            }
            HandleDrop(typeName, drop);
            e.Handled = true;
        }

        /// <summary>
        /// 拖放落点的实际处理（Drop 事件与自动化回归共用）。
        /// 返回一行描述，方便日志核对。
        /// </summary>
        internal string HandleDrop(string typeName, Point drop)
        {
            FdclControlCatalog.CatalogEntry entry = ResolveCatalogEntry(typeName);
            if (entry == null)
            {
                return "NOTFOUND " + typeName;
            }
            int before = CountControls(_root);
            AddControlAt(entry, _root, drop.X, drop.Y);
            int after = CountControls(_root);
            double x = _selected != null ? _selected.GetValue("X", -1.0) : -1;
            double y = _selected != null ? _selected.GetValue("Y", -1.0) : -1;
            return "added=" + entry.Type + " controls=" + before + "->" + after
                + " xy=" + x + "," + y;
        }

        private static int CountControls(FdclControl root)
        {
            if (root == null) return 0;
            int count = 1;
            foreach (FdclControl child in root.Children)
            {
                count += CountControls(child);
            }
            return count;
        }

        /// <summary>自动化：把当前选中控件移到指定坐标（等价于拖动结束时的写回）。</summary>
        internal string AutomationMoveSelected(double x, double y)
        {
            if (_selected == null || ReferenceEquals(_selected, _root))
            {
                return "noSelection";
            }
            PushUndo();
            _selected.Set("X", x);
            _selected.Set("Y", y);
            AfterEdit("自动化移动", false);
            return "moved=" + _selected.Type + " xy=" + x + "," + y
                + " controls=" + CountControls(_root);
        }

        /// <summary>自动化：导出当前文档 JSON（保存走对话框，回归里用这个核对序列化结果）。</summary>
        internal string ExportJson()
        {
            try { return FdclSerializer.Serialize(_doc); }
            catch (Exception ex) { return "SERIALIZE_FAIL " + ex.Message; }
        }

        /// <summary>自动化：当前设计摘要（控件总数 / 有坐标的控件数 / 校验问题数）。</summary>
        internal string DumpDesignState()
        {
            int total = CountControls(_root);
            int positioned = 0;
            CountPositioned(_root, ref positioned);
            return "controls=" + total + " positioned=" + positioned
                + " dialogs=" + _doc.Dialogs.Count
                + " selected=" + (_selected != null ? _selected.DisplayName : "(无)")
                + " dirty=" + _dirty;
        }

        // ==================================================================
        // 自动化：全功能体检
        // ==================================================================

        /// <summary>
        /// 把设计器的每条功能都跑一遍，逐项输出 OK/FAIL。
        ///
        /// 目的不是"证明拖放能用"（那由 --fdcltest 管），而是用户要求的
        /// "同步检查所有功能是否可用" —— 工具箱搜索、双击添加、复制、删除、
        /// 撤销/重做、校验、大纲同步、属性面板、源码往返、序列化往返、
        /// 命中测试（点哪个控件就该选中哪个）全部逐条核对。
        /// </summary>
        internal string AutomationAudit()
        {
            var sb = new System.Text.StringBuilder();
            int pass = 0, fail = 0;
            Action<string, bool, string> check = (name, ok, detail) =>
            {
                if (ok) pass++; else fail++;
                sb.AppendLine("  [" + (ok ? "PASS" : "FAIL") + "] " + name
                    + (string.IsNullOrEmpty(detail) ? string.Empty : "  " + detail));
            };

            // 1) 新建 → 空文档只有一个 Dialog
            NewDocumentCore();
            RefreshAll();
            SelectFirst();
            check("新建文档", CountControls(_root) == 1 && _doc.Dialogs.Count == 1,
                "controls=" + CountControls(_root));

            // 2) 工具箱搜索过滤：搜"文本"应该只剩文本相关项，清空后恢复全量
            int allItems = CountToolboxEntries();
            _toolSearch.Text = "文本";
            int filtered = CountToolboxEntries();
            _toolSearch.Text = string.Empty;
            int restored = CountToolboxEntries();
            check("工具箱搜索", allItems > 10 && filtered > 0 && filtered < allItems && restored == allItems,
                "全部=" + allItems + " 过滤后=" + filtered + " 清空后=" + restored);

            // 3) 双击添加：选中工具箱第一项 → AddSelectedToolboxEntry
            SelectFirstToolboxEntry();
            int beforeAdd = CountControls(_root);
            AddSelectedToolboxEntry();
            int afterAdd = CountControls(_root);
            check("双击添加到容器", afterAdd == beforeAdd + 1, beforeAdd + "->" + afterAdd);

            // 4) 复制 / 删除
            int beforeDup = CountControls(_root);
            DuplicateSelected();
            int afterDup = CountControls(_root);
            check("复制控件", afterDup == beforeDup + 1, beforeDup + "->" + afterDup);

            DuplicateSelected();
            int beforeDel = CountControls(_root);
            DeleteSelected();
            int afterDel = CountControls(_root);
            check("删除控件", beforeDel == afterDup + 1 && afterDel == beforeDel - 1,
                beforeDel + "->" + afterDel);

            // 5) 撤销 / 重做：撤销应回到删除前，重做应回到删除后
            Undo();
            int afterUndo = CountControls(_root);
            Redo();
            int afterRedo = CountControls(_root);
            check("撤销/重做", afterUndo == beforeDel && afterRedo == afterDel,
                "撤销后=" + afterUndo + "(期望" + beforeDel + ") 重做后=" + afterRedo + "(期望" + afterDel + ")");

            // 6) 大纲与设计树同构：大纲根节点的子节点数 == Dialog 直接子控件数
            int outlineChildren = 0;
            if (_outline != null && _outline.Items.Count > 0)
            {
                outlineChildren = ((TreeViewItem)_outline.Items[0]).Items.Count;
            }
            check("大纲同步", outlineChildren == _root.Children.Count,
                "大纲=" + outlineChildren + " 实际=" + _root.Children.Count);

            // 7) 属性面板：选中子控件后应有行（含位置 X/Y）
            if (_root.Children.Count > 0) Select(_root.Children[0]);
            check("属性面板生成", _propHost != null && _propHost.Children.Count > 0,
                "行数=" + (_propHost != null ? _propHost.Children.Count : -1));

            // 8) 校验：不应崩，返回问题数
            int problems = Validate();
            check("校验运行", problems >= 0, "问题数=" + problems);

            // 9) 源码往返：设计器 → JSON → 解析回文档，控件数与类型一致
            string json = ExportJson();
            FdclDocument back = FdclSerializer.Deserialize(json);
            bool sameTree = back.Dialogs.Count == 1 && CountControls(back.Dialogs[0]) == CountControls(_root);
            check("序列化往返", sameTree, "json=" + json.Length + "B controls="
                + (back.Dialogs.Count > 0 ? CountControls(back.Dialogs[0]) : -1));

            // 10) 应用到设计器：改 JSON 里的标题，ApplyCode 后设计器应接住
            string edited = json.Replace("\"新对话框\"", "\"体检标题\"");
            _codeBox.Text = edited;
            ApplyCode();
            bool applied = ExportJson().IndexOf("体检标题", StringComparison.Ordinal) >= 0;
            check("应用到设计器", applied, applied ? "标题已更新" : "标题未生效");

            // 11) 从设计器刷新：手工改坏 _codeBox 文本，刷新应还原
            _codeBox.Text = "{ 这不是 JSON";
            RefreshCode();
            bool refreshed = _codeBox.Text.IndexOf("dialog", StringComparison.Ordinal) >= 0;
            check("从设计器刷新", refreshed, "长度=" + _codeBox.Text.Length);

            // 12) 命中测试：Render 出来的元素能被反查回 FdclControl（点选/拖动的前提）
            bool hit = false;
            string hitDetail = "无法反查";
            var rendered = FdclRenderer.Render(_root,
                new FdclRenderOptions { Interactive = false, UseHandyControl = true }) as FrameworkElement;
            if (rendered != null)
            {
                rendered.Measure(new Size(480, 340));
                rendered.Arrange(new Rect(0, 0, 480, 340));
                FdclControl back2 = FindControlFromSource(rendered);
                bool rootOk = ReferenceEquals(back2, _root);
                int childHits = 0;
                foreach (FdclControl child in _root.Children)
                {
                    FrameworkElement childEl = FindElementIn(rendered, child);
                    if (childEl != null && ReferenceEquals(FindControlFromSource(childEl), child)) childHits++;
                }
                hit = rootOk && childHits == _root.Children.Count;
                hitDetail = "根=" + (rootOk ? "OK" : "NG")
                    + " 子控件命中=" + childHits + "/" + _root.Children.Count;
            }
            check("命中测试（可点选）", hit, hitDetail);

            // 13) 保存/加载往返（临时文件，不碰用户文件）
            string temp = Path.Combine(Path.GetTempPath(), "fp_fdcl_audit_" + Guid.NewGuid().ToString("N") + ".fdcl");
            try
            {
                FdclSerializer.Save(_doc, temp);
                FdclDocument loaded = FdclSerializer.Load(temp);
                check("保存/加载 .fdcl", loaded != null && loaded.Dialogs.Count == 1
                    && CountControls(loaded.Dialogs[0]) == CountControls(_root),
                    "文件=" + new FileInfo(temp).Length + "B");
            }
            catch (Exception ex)
            {
                check("保存/加载 .fdcl", false, ex.Message);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }

            // 14) 输入区可读性：源码框/属性输入框必须是"深底浅字"（或浅底深字），
            //     不能出现白底 + 浅灰字（深色主题最典型的翻车现场）。
            check("输入区对比度", InputContrastOk(_codeBox), DescribeContrast(_codeBox, "源码框"));
            check("属性框对比度", InputContrastOk(_propHost), DescribeContrast(_propHost, "属性框"));

            sb.AppendLine("fdclaudit: " + (fail == 0 ? "ALL PASSED" : fail + " FAILED")
                + " (pass=" + pass + " fail=" + fail + ")");
            return sb.ToString();
        }

        /// <summary>递归找第一个 TextBox，核对它与文字颜色的对比度是否够读。</summary>
        private static bool InputContrastOk(DependencyObject root)
        {
            TextBox box = FindFirstTextBox(root);
            if (box == null) return false;
            return ContrastRatio(box.Background, box.Foreground) >= 3.0;
        }

        private static string DescribeContrast(DependencyObject root, string label)
        {
            TextBox box = FindFirstTextBox(root);
            if (box == null) return label + ": 没找到输入框";
            return label + ": 底=" + ToHex(box.Background) + " 字=" + ToHex(box.Foreground)
                + " 对比度=" + ContrastRatio(box.Background, box.Foreground).ToString("0.0");
        }

        private static TextBox FindFirstTextBox(DependencyObject root)
        {
            if (root == null) return null;
            var box = root as TextBox;
            if (box != null) return box;
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                TextBox hit = FindFirstTextBox(VisualTreeHelper.GetChild(root, i));
                if (hit != null) return hit;
            }
            return null;
        }

        private static string ToHex(Brush brush)
        {
            var solid = brush as SolidColorBrush;
            if (solid == null) return brush == null ? "(null)" : brush.ToString();
            return "#" + solid.Color.R.ToString("X2") + solid.Color.G.ToString("X2") + solid.Color.B.ToString("X2");
        }

        /// <summary>WCAG 相对亮度对比度（1~21）。</summary>
        private static double ContrastRatio(Brush back, Brush fore)
        {
            double l1 = RelativeLuminance(back);
            double l2 = RelativeLuminance(fore);
            if (l1 < l2) { double t = l1; l1 = l2; l2 = t; }
            return (l1 + 0.05) / (l2 + 0.05);
        }

        private static double RelativeLuminance(Brush brush)
        {
            var solid = brush as SolidColorBrush;
            if (solid == null) return 0.0;
            Color c = solid.Color;
            return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        }

        private static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        /// <summary>工具箱里真正可添加的条目数（不含分类标题行）。</summary>
        private int CountToolboxEntries()
        {
            if (_toolList == null) return 0;
            int count = 0;
            foreach (object o in _toolList.Items)
            {
                var item = o as ListBoxItem;
                if (item != null && item.Tag is FdclControlCatalog.CatalogEntry) count++;
            }
            return count;
        }

        /// <summary>把工具箱里第一个"可添加"条目设为选中（模拟用户点一下）。</summary>
        private void SelectFirstToolboxEntry()
        {
            if (_toolList == null) return;
            foreach (object o in _toolList.Items)
            {
                var item = o as ListBoxItem;
                var entry = item != null ? item.Tag as FdclControlCatalog.CatalogEntry : null;
                // 跳过「对话框」：一个文档只允许一个顶层 Dialog，加它会被拒绝，
                // 体检脚本拿它当第一个条目会导致后面所有用例没有对象。
                if (entry != null && entry.Type != FdclControlType.Dialog)
                {
                    _toolList.SelectedItem = item;
                    return;
                }
            }
        }

        private static void CountPositioned(FdclControl node, ref int positioned)
        {
            if (node == null) return;
            if (node.Get("X") != null || node.Get("Y") != null) positioned++;
            foreach (FdclControl child in node.Children) CountPositioned(child, ref positioned);
        }

        private static FdclControlCatalog.CatalogEntry ResolveCatalogEntry(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return null;
            foreach (string cat in FdclControlCatalog.Categories)
            {
                foreach (FdclControlCatalog.CatalogEntry en in FdclControlCatalog.ByCategory(cat))
                {
                    if (string.Equals(en.Type.ToString(), typeName, StringComparison.Ordinal))
                    {
                        return en;
                    }
                }
            }
            return null;
        }

        /// <summary>在指定位置添加控件（拖放落点 / 双击默认位置都走这里）。</summary>
        private void AddControlAt(FdclControlCatalog.CatalogEntry entry, FdclControl parent,
            double x, double y)
        {
            if (entry == null) return;
            if (entry.Type == FdclControlType.Dialog)
            {
                UpdateStatus("一个文档只支持一个顶层对话框");
                return;
            }
            if (parent == null) parent = _root;
            if (!parent.IsContainer)
            {
                parent = TargetContainer();
            }
            if (x < 0) x = 0;
            if (y < 0) y = 0;

            PushUndo();
            var ctrl = new FdclControl(entry.Type) { Name = UniqueName(entry.Type) };
            if (!ctrl.IsContainer)
            {
                ctrl.Key = MakeUniqueKey(entry.Type);
                ctrl.Set("Content", entry.DisplayName);
                ctrl.Set("Width", 120.0);
                ctrl.Set("Height", 28.0);
            }
            else
            {
                // 容器也要给个默认尺寸：不给的话 GroupBox / Panel 渲染出来是 0x0，
                // 画布上只剩一条细线，属性面板里「宽 × 高」显示 0 × 0，
                // 用户会以为"拖进来没成功"或者"控件坏了"。
                ctrl.Set("Width", 200.0);
                ctrl.Set("Height", 120.0);
            }
            // 落点对齐到 4px 网格，避免手抖出一堆小数
            ctrl.Set("X", Math.Round(x / 4) * 4);
            ctrl.Set("Y", Math.Round(y / 4) * 4);
            parent.Children.Add(ctrl);

            _selected = ctrl;
            _dirty = true;
            RefreshAll();
            Select(ctrl);
            UpdateTitle();
            UpdateStatus("已添加 " + entry.DisplayName + " 于 (" + ctrl.GetValue("X", 0.0)
                + ", " + ctrl.GetValue("Y", 0.0) + ")");
        }

        private void AddSelectedToolboxEntry()
        {
            FdclControlCatalog.CatalogEntry entry = (_toolList?.SelectedItem as ListBoxItem)?.Tag as FdclControlCatalog.CatalogEntry;
            if (entry == null) return;
            FdclControl parent = TargetContainer();
            // 双击添加：排在当前内容下方，不跟已有控件叠在一起
            AddControlAt(entry, parent, 12, NextFreeY(parent));
        }

        private static double NextFreeY(FdclControl parent)
        {
            double bottom = 0;
            if (parent != null)
            {
                foreach (FdclControl child in parent.Children)
                {
                    double y = child.GetValue("Y", 0.0) + child.GetValue("Height", 28.0);
                    if (y > bottom) bottom = y;
                }
            }
            return bottom <= 0 ? 12 : bottom + 8;
        }

        private FdclControl TargetContainer()
        {
            FdclControl target = _selected;
            while (target != null && !target.IsContainer) target = FindParent(target);
            return target ?? _root;
        }

        private string UniqueName(FdclControlType type)
        {
            string baseName = type.ToString();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectAll(_root, c => { if (!string.IsNullOrEmpty(c.Name)) used.Add(c.Name); });
            int i = 1;
            while (used.Contains(baseName + i)) i++;
            return baseName + i;
        }

        private string MakeUniqueKey(FdclControlType type)
        {
            string baseName = char.ToLowerInvariant(type.ToString()[0]) + type.ToString().Substring(1);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (FdclControl c in _doc.AllKeyControls())
            {
                if (!string.IsNullOrEmpty(c.Key)) used.Add(c.Key);
            }
            int i = 1;
            while (used.Contains(baseName + i)) i++;
            return baseName + i;
        }

        private void DuplicateSelected()
        {
            if (_selected == null || ReferenceEquals(_selected, _root))
            {
                UpdateStatus("先选中一个控件再复制");
                return;
            }
            FdclControl parent = FindParent(_selected);
            if (parent == null) return;

            PushUndo();
            FdclControl copy = CloneControl(_selected);
            copy.Name = UniqueName(copy.Type);
            if (!string.IsNullOrEmpty(copy.Key)) copy.Key = MakeUniqueKey(copy.Type);
            int index = parent.Children.IndexOf(_selected);
            if (index >= 0) parent.Children.Insert(index + 1, copy);
            else parent.Children.Add(copy);

            _selected = copy;
            _dirty = true;
            RefreshAll();
            Select(copy);
            UpdateTitle();
            UpdateStatus("已复制 " + copy.DisplayName);
        }

        private static FdclControl CloneControl(FdclControl src)
        {
            var ctrl = new FdclControl(src.Type) { Key = src.Key, Name = src.Name, Line = src.Line };
            foreach (FdclProperty p in src.Properties)
            {
                ctrl.Properties.Add(new FdclProperty(p.Name, p.Value, p.Category));
            }
            foreach (FdclControl child in src.Children) ctrl.Children.Add(CloneControl(child));
            return ctrl;
        }

        private void DeleteSelected()
        {
            if (_selected == null || ReferenceEquals(_selected, _root))
            {
                UpdateStatus("顶层对话框不能删除");
                return;
            }
            FdclControl parent = FindParent(_selected);
            if (parent == null) return;

            PushUndo();
            string name = _selected.DisplayName;
            parent.Children.Remove(_selected);
            _selected = parent;
            _dirty = true;
            RefreshAll();
            Select(parent);
            UpdateTitle();
            UpdateStatus("已删除 " + name);
        }

        private FdclControl FindParent(FdclControl target)
        {
            return FindParentIn(_root, target);
        }

        private static FdclControl FindParentIn(FdclControl node, FdclControl target)
        {
            if (node == null) return null;
            foreach (FdclControl child in node.Children)
            {
                if (ReferenceEquals(child, target)) return node;
                FdclControl found = FindParentIn(child, target);
                if (found != null) return found;
            }
            return null;
        }

        private static void CollectAll(FdclControl node, Action<FdclControl> visit)
        {
            if (node == null) return;
            visit(node);
            foreach (FdclControl child in node.Children) CollectAll(child, visit);
        }

        // ==================================================================
        // 文件
        // ==================================================================

        private void NewDocument(bool confirm)
        {
            if (confirm && !ConfirmDiscard()) return;
            NewDocumentCore();
            _filePath = null;
            _dirty = false;
            _undo.Clear();
            _redo.Clear();
            RefreshAll();
            SelectFirst();
            UpdateTitle();
            UpdateStatus("已新建文档");
        }

        private bool ConfirmDiscard()
        {
            if (!_dirty) return true;
            MessageBoxResult r = MessageBox.Show(this, "当前文档有未保存的修改，要保存吗？", "Fdcl 设计器",
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return false;
            if (r == MessageBoxResult.Yes)
            {
                SaveFile();
                return !_dirty;
            }
            return true;
        }

        private void OpenFile()
        {
            if (!ConfirmDiscard()) return;
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "打开界面文件",
                Filter = "Fdcl 文档 (*.fdcl)|*.fdcl|OpenDCL (*.odcl)|*.odcl|DCL 文件 (*.dcl)|*.dcl|LSP 内嵌 DCL (*.lsp;*.lisp;*.mnl)|*.lsp;*.lisp;*.mnl|所有文件 (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) != true) return;

            try
            {
                FdclDocument doc = string.Equals(Path.GetExtension(dlg.FileName), ".fdcl", StringComparison.OrdinalIgnoreCase)
                    ? FdclSerializer.Load(dlg.FileName)
                    : OdclConverter.ConvertFromFile(dlg.FileName);
                if (doc == null || doc.Dialogs.Count == 0)
                {
                    UpdateStatus("未能从文件解析出对话框：" + Path.GetFileName(dlg.FileName));
                    return;
                }
                LoadDocument(doc, dlg.FileName);
                UpdateStatus("已打开 " + Path.GetFileName(dlg.FileName));
            }
            catch (Exception ex)
            {
                UpdateStatus("打开失败：" + ex.Message);
            }
        }

        private void SaveFile()
        {
            if (string.IsNullOrEmpty(_filePath) ||
                !string.Equals(Path.GetExtension(_filePath), ".fdcl", StringComparison.OrdinalIgnoreCase))
            {
                SaveFileAs();
                return;
            }
            try
            {
                FdclSerializer.Save(_doc, _filePath);
                _doc.SourcePath = _filePath;
                _dirty = false;
                UpdateTitle();
                UpdateStatus("已保存 " + Path.GetFileName(_filePath));
            }
            catch (Exception ex)
            {
                UpdateStatus("保存失败：" + ex.Message);
            }
        }

        private void SaveFileAs()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "另存为 Fdcl",
                Filter = "Fdcl 文档 (*.fdcl)|*.fdcl|所有文件 (*.*)|*.*",
                DefaultExt = ".fdcl",
                FileName = string.IsNullOrEmpty(_filePath)
                    ? "dialog.fdcl"
                    : Path.GetFileNameWithoutExtension(_filePath) + ".fdcl"
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                _doc.SourcePath = dlg.FileName;
                FdclSerializer.Save(_doc, dlg.FileName);
                _filePath = dlg.FileName;
                _dirty = false;
                UpdateTitle();
                UpdateStatus("已保存 " + Path.GetFileName(_filePath));
            }
            catch (Exception ex)
            {
                UpdateStatus("保存失败：" + ex.Message);
            }
        }

        // ==================================================================
        // 校验
        // ==================================================================

        private sealed class Problem
        {
            public string Message;
            public FdclControl Target;
        }

        private int Validate()
        {
            if (_problemList == null) return 0;
            var problems = new List<Problem>();

            if (_root == null)
            {
                problems.Add(new Problem { Message = "没有可用的对话框" });
            }
            else
            {
                var keys = new Dictionary<string, FdclControl>(StringComparer.OrdinalIgnoreCase);
                CollectAll(_root, ctrl =>
                {
                    if (!string.IsNullOrEmpty(ctrl.Key))
                    {
                        if (keys.ContainsKey(ctrl.Key))
                        {
                            problems.Add(new Problem
                            {
                                Message = "重复键名 [" + ctrl.Key + "]：" + ctrl.DisplayName,
                                Target = ctrl
                            });
                        }
                        else
                        {
                            keys[ctrl.Key] = ctrl;
                        }
                    }

                    FdclProperty w = ctrl.Get("Width");
                    if (w != null && w.DoubleValue <= 0)
                        problems.Add(new Problem { Message = "宽度必须为正数：" + ctrl.DisplayName, Target = ctrl });

                    FdclProperty h = ctrl.Get("Height");
                    if (h != null && h.DoubleValue <= 0)
                        problems.Add(new Problem { Message = "高度必须为正数：" + ctrl.DisplayName, Target = ctrl });

                    if (ctrl.Type == FdclControlType.Button || ctrl.Type == FdclControlType.Label ||
                        ctrl.Type == FdclControlType.TextBlock)
                    {
                        string text = ctrl.GetText("Content") ?? ctrl.GetText("Text") ?? ctrl.GetText("label");
                        if (string.IsNullOrWhiteSpace(text))
                            problems.Add(new Problem { Message = "文字内容为空：" + ctrl.DisplayName, Target = ctrl });
                    }
                });

                if (_root.Children.Count == 0)
                    problems.Add(new Problem { Message = "对话框里没有任何控件", Target = _root });
            }

            _problemList.Items.Clear();
            if (problems.Count == 0)
            {
                _problemList.Items.Add(new ListBoxItem { Content = "✔ 没有发现问题", IsEnabled = false });
            }
            else
            {
                foreach (Problem p in problems)
                {
                    var item = new ListBoxItem
                    {
                        Content = p.Message,
                        Tag = p,
                        ToolTip = p.Target != null ? "双击定位到 " + p.Target.DisplayName : p.Message
                    };
                    _problemList.Items.Add(item);
                }
            }
            return problems.Count;
        }

        private void ValidateAndShow()
        {
            int count = Validate();
            if (_rightTabs != null) _rightTabs.SelectedIndex = 2;
            UpdateStatus(count == 0 ? "校验通过，没有发现问题" : "发现 " + count + " 个问题");
        }

        private void SelectProblemTarget()
        {
            Problem p = (_problemList?.SelectedItem as ListBoxItem)?.Tag as Problem;
            if (p?.Target == null) return;
            Select(p.Target);
            if (_rightTabs != null) _rightTabs.SelectedIndex = 0;
            UpdateStatus("已定位到 " + p.Target.DisplayName);
        }

        // ==================================================================
        // 预览运行
        // ==================================================================

        private void PreviewRun()
        {
            if (_root == null) return;
            FdclDocument clone = FdclSerializer.Deserialize(FdclSerializer.Serialize(_doc));
            if (clone.Dialogs.Count == 0)
            {
                UpdateStatus("没有可预览的对话框");
                return;
            }

            FdclRuntime runtime = null;
            try
            {
                AppendLog("── 预览开始：" + _root.Name);
                runtime = new FdclRuntime();
                string reason = runtime.Show(clone, _root.Name, (key, action) =>
                {
                    AppendLog("  [" + key + "] " + action);
                });
                AppendLog("── 预览结束：" + reason);
                if (_bottomTabs != null) _bottomTabs.SelectedIndex = 1;
                UpdateStatus("预览结束：" + reason);
            }
            catch (Exception ex)
            {
                AppendLog("预览异常：" + ex.Message);
                UpdateStatus("预览异常：" + ex.Message);
            }
            finally
            {
                if (runtime != null) runtime.Dispose();
            }
        }

        private void AppendLog(string line)
        {
            if (_runLog == null) return;
            _runLog.AppendText(line + Environment.NewLine);
            _runLog.ScrollToEnd();
        }

        // ==================================================================
        // 标题 / 状态 / 快捷键 / 关闭
        // ==================================================================

        private void UpdateTitle()
        {
            string name = string.IsNullOrEmpty(_filePath) ? "未命名.fdcl" : Path.GetFileName(_filePath);
            Title = name + (_dirty ? " *" : string.Empty) + " — Fdcl 界面设计器";
        }

        private void UpdateStatus(string message)
        {
            if (_statusText != null) _statusText.Text = message;
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            bool inText = Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase ||
                          Keyboard.FocusedElement is ComboBox;

            if (e.KeyboardDevice.Modifiers == ModifierKeys.Control)
            {
                switch (e.Key)
                {
                    case Key.N: NewDocument(true); e.Handled = true; return;
                    case Key.O: OpenFile(); e.Handled = true; return;
                    case Key.S: SaveFile(); e.Handled = true; return;
                    case Key.Z: Undo(); e.Handled = true; return;
                    case Key.Y: Redo(); e.Handled = true; return;
                    case Key.D: DuplicateSelected(); e.Handled = true; return;
                    case Key.Enter: PreviewRun(); e.Handled = true; return;
                }
            }

            if (!inText && e.Key == Key.Delete)
            {
                DeleteSelected();
                e.Handled = true;
            }
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // 自动化/截图模式下不能弹「是否保存」：没人点那个框，进程会一直挂着，
            // 表现为 timeout 杀掉、退出码 124（--windowshot --fdclseed 就踩过这个坑）。
            if (FreePressIde.App.IsAutomationRun) return;
            if (!ConfirmDiscard()) e.Cancel = true;
        }
    }
}
