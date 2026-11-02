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
                VerticalContentAlignment = VerticalAlignment.Stretch
            };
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
            var surface = new Grid { Background = Brushes.White };
            surface.Children.Add(content);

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

            content.PreviewMouseLeftButtonDown += (s, e) =>
            {
                FdclControl ctrl = FindControlFromSource(e.OriginalSource as DependencyObject);
                if (ctrl != null)
                {
                    Select(ctrl);
                    if (_rightTabs != null) _rightTabs.SelectedIndex = 0;
                }
                e.Handled = true;
            };

            _previewGrid = surface;
            _previewHost.Content = surface;
            Dispatcher.BeginInvoke(new Action(UpdateSelectionBox), System.Windows.Threading.DispatcherPriority.Loaded);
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

        private void AddSelectedToolboxEntry()
        {
            FdclControlCatalog.CatalogEntry entry = (_toolList?.SelectedItem as ListBoxItem)?.Tag as FdclControlCatalog.CatalogEntry;
            if (entry == null) return;
            AddControl(entry, TargetContainer());
        }

        private FdclControl TargetContainer()
        {
            FdclControl target = _selected;
            while (target != null && !target.IsContainer) target = FindParent(target);
            return target ?? _root;
        }

        private void AddControl(FdclControlCatalog.CatalogEntry entry, FdclControl parent)
        {
            if (parent == null || entry == null) return;
            if (entry.Type == FdclControlType.Dialog)
            {
                UpdateStatus("一个文档只支持一个顶层对话框");
                return;
            }

            PushUndo();
            var ctrl = new FdclControl(entry.Type) { Name = UniqueName(entry.Type) };
            if (!ctrl.IsContainer)
            {
                ctrl.Key = MakeUniqueKey(entry.Type);
                ctrl.Set("Content", entry.DisplayName);
                ctrl.Set("Width", 120.0);
                ctrl.Set("Height", 28.0);
            }
            if (parent.Type == FdclControlType.Canvas)
            {
                ctrl.Set("X", 12.0 + parent.Children.Count * 10);
                ctrl.Set("Y", 12.0 + parent.Children.Count * 10);
            }
            parent.Children.Add(ctrl);
            _selected = ctrl;
            _dirty = true;
            RefreshAll();
            Select(ctrl);
            UpdateTitle();
            UpdateStatus("已添加 " + entry.DisplayName);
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
            if (!ConfirmDiscard()) e.Cancel = true;
        }
    }
}
