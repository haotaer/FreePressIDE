using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using FreePressIde.Editing;
using FreePressIde.Themes;

namespace FreePressIde.Xaml
{
    /// <summary>
    /// WPF 拖拽设计器（三栏：工具箱 / 结构树 + 设计画布 + 属性 / XAML）。
    ///
    /// 布局一律用 Grid 行列表打格，不再用 DockPanel 叠放 ——
    /// 旧版把"工具箱标题"加在 ListBox 之后（ListBox 成了 LastChild 填满并盖住标题），
    /// 又把底部状态条加进第 0 列，直接把工具箱左上角压住。
    /// </summary>
    public sealed class WpfDesignerWindow : Window
    {
        private readonly ListBox _toolbox;
        private readonly ListBox _categoryList;
        private readonly Canvas _canvas;
        private readonly Border _canvasFrame;
        private readonly TreeView _structure;
        private readonly ICSharpCode.AvalonEdit.TextEditor _xamlEditor;
        private readonly HandyControl.Controls.PropertyGrid _propertyGrid;
        private readonly TextBlock _status;
        private readonly TextBlock _selectionInfo;
        private readonly DispatcherTimer _xamlDebounce;
        private readonly TextBlock _emptyHint;
        private readonly TextBlock _propertyHint;
        // 位置/尺寸编辑带（PropertyGrid 不列 Canvas.Left/Top 这类附加属性）
        private FrameworkElement _geomBar;
        private TextBox _geomX;
        private TextBox _geomY;
        private TextBox _geomW;
        private TextBox _geomH;

        private FrameworkElement _selected;
        /// <summary>当前选中的全部控件（Ctrl/Shift 点选可多选，主选中是 _selected）。</summary>
        private readonly List<FrameworkElement> _selection = new List<FrameworkElement>();
        private readonly Dictionary<FrameworkElement, Point> _dragOrigins = new Dictionary<FrameworkElement, Point>();
        private Point _dragStart;
        private bool _dragging;
        private bool _syncing;                 // 防止"画布→XAML→画布"互相触发
        private string _filePath;              // 从工程树双击进来时的源文件（保存时不再弹框）

        public WpfDesignerWindow()
        {
            Title = "XAML 设计器 — 拖拽布局 / 实时预览 / 属性编辑";
            Width = 1460;
            Height = 880;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            // ================= 外层：工具栏 / 主体 / 状态栏 =================
            var outer = new Grid();
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            outer.Children.Add(BuildToolbar());

            // ================= 主体三栏 =================
            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(214), MinWidth = 150 });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 260 });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400), MinWidth = 240 });
            Grid.SetRow(body, 1);
            outer.Children.Add(body);

            // ---------- 第 1 列：工具箱（上）+ 结构树（下） ----------
            var leftGrid = new Grid();
            leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
            leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) });
            leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
            leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.Children.Add(leftGrid);

            var toolPanel = new Grid();
            toolPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            toolPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            toolPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            toolPanel.Children.Add(SectionHeader("工具箱 · 双击或拖到画布"));

            _categoryList = new ListBox
            {
                Height = 92,
                Margin = new Thickness(6, 0, 6, 4),
                BorderThickness = new Thickness(1)
            };
            IdeTheme.List(_categoryList);
            _categoryList.SelectionChanged += (s, e) => FillToolbox();
            Grid.SetRow(_categoryList, 1);
            toolPanel.Children.Add(_categoryList);

            _toolbox = new ListBox { Margin = new Thickness(6, 0, 6, 6), BorderThickness = new Thickness(1) };
            IdeTheme.List(_toolbox);
            _toolbox.MouseDoubleClick += Toolbox_MouseDoubleClick;
            _toolbox.PreviewMouseLeftButtonDown += Toolbox_PreviewMouseLeftButtonDown;
            _toolbox.MouseMove += Toolbox_MouseMove;
            Grid.SetRow(_toolbox, 2);
            toolPanel.Children.Add(_toolbox);
            leftGrid.Children.Add(toolPanel);

            var leftSplitter = new GridSplitter
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                ResizeDirection = GridResizeDirection.Rows
            };
            IdeTheme.Bind(leftSplitter, Control.BackgroundProperty, IdeTheme.BorderKey);
            leftGrid.Children.Add(leftSplitter);
            Grid.SetRow(leftGrid.Children[leftGrid.Children.Count - 1], 1);

            var structurePanel = new Grid();
            structurePanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            structurePanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            structurePanel.Children.Add(SectionHeader("结构树"));
            _structure = new TreeView { Margin = new Thickness(6, 0, 6, 6) };
            _structure.SelectedItemChanged += Structure_SelectedItemChanged;
            Grid.SetRow(_structure, 1);
            structurePanel.Children.Add(_structure);
            leftGrid.Children.Add(structurePanel);
            Grid.SetRow(structurePanel, 2);

            var hint = new TextBlock
            {
                Text = "提示：Delete 删除选中，方向键微调 1px（Shift 为 10px）",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(8, 0, 8, 6)
            };
            IdeTheme.ForeDim(hint);
            leftGrid.Children.Add(hint);
            Grid.SetRow(hint, 3);

            var colSplitter1 = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch };
            IdeTheme.Bind(colSplitter1, Control.BackgroundProperty, IdeTheme.BorderKey);
            body.Children.Add(colSplitter1);
            Grid.SetColumn(body.Children[body.Children.Count - 1], 1);

            // ---------- 第 3 列：设计画布 ----------
            var canvasPanel = new Grid();
            IdeTheme.FillPanel(canvasPanel);
            canvasPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            canvasPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var canvasBar = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 4, 8, 4)
            };
            IdeTheme.Section(canvasBar);
            var canvasBarDock = new DockPanel();
            _selectionInfo = new TextBlock
            {
                Text = "未选中控件",
                VerticalAlignment = VerticalAlignment.Center
            };
            IdeTheme.ForeDim(_selectionInfo);
            canvasBarDock.Children.Add(_selectionInfo);
            canvasBar.Child = canvasBarDock;
            canvasPanel.Children.Add(canvasBar);

            _canvas = new Canvas
            {
                Background = Brushes.White,
                Width = 700,
                Height = 500
            };
            _canvas.MouseLeftButtonDown += Canvas_MouseLeftButtonDown;
            _canvas.MouseLeftButtonUp += Canvas_MouseLeftButtonUp;
            _canvas.MouseMove += Canvas_MouseMove;
            // 元素尺寸可能在属性面板/外部被改，选中框跟着布局走
            _canvas.LayoutUpdated += (s, e) => { if (_selected != null) SyncAdorn(); };

            _emptyHint = new TextBlock
            {
                Text = "从左侧工具箱双击控件开始，或直接在右下角编辑 XAML",
                Foreground = new SolidColorBrush(Color.FromRgb(0xA8, 0xAE, 0xB8)),
                FontSize = 13,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(_emptyHint, 24);
            Canvas.SetTop(_emptyHint, 12);
            _canvas.Children.Add(_emptyHint);

            _canvasFrame = new Border
            {
                Child = _canvas,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xC9, 0xCE, 0xD6)),
                BorderThickness = new Thickness(1),
                Background = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 8,
                    ShadowDepth = 2,
                    Opacity = 0.12
                }
            };

            var scroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(16)
            };
            IdeTheme.Bind(scroll, Control.BackgroundProperty, IdeTheme.BackgroundKey);
            scroll.Content = _canvasFrame;
            Grid.SetRow(scroll, 1);
            canvasPanel.Children.Add(scroll);

            body.Children.Add(canvasPanel);
            Grid.SetColumn(canvasPanel, 2);

            var colSplitter2 = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch };
            IdeTheme.Bind(colSplitter2, Control.BackgroundProperty, IdeTheme.BorderKey);
            body.Children.Add(colSplitter2);
            Grid.SetColumn(body.Children[body.Children.Count - 1], 3);

            // ---------- 第 5 列：XAML 源码（上）+ 属性（下） ----------
            var rightGrid = new Grid();
            IdeTheme.FillPanel(rightGrid);
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(240), MinHeight = 90 });

            var xamlHeader = new DockPanel();
            IdeTheme.Bind(xamlHeader, Panel.BackgroundProperty, IdeTheme.SectionKey);
            var xamlHeaderText = new TextBlock
            {
                Text = "XAML 源码（改动自动同步到画布）",
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(8, 6, 8, 6)
            };
            IdeTheme.Fore(xamlHeaderText);
            xamlHeader.Children.Add(xamlHeaderText);
            rightGrid.Children.Add(xamlHeader);

            _xamlEditor = new ICSharpCode.AvalonEdit.TextEditor
            {
                ShowLineNumbers = true,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12.5,
                WordWrap = false
            };
            if (ThemeManager.Instance != null)
            {
                ThemeManager.Instance.TrackEditor(_xamlEditor);
                Closed += (s, e) => ThemeManager.Instance.UntrackEditor(_xamlEditor);
            }
            _xamlEditor.SyntaxHighlighting =
                ICSharpCode.AvalonEdit.Highlighting.HighlightingManager.Instance.GetDefinition("XML");
            _xamlEditor.TextChanged += (s, e) =>
            {
                if (_syncing) return;
                _xamlDebounce.Stop();
                _xamlDebounce.Start();
            };
            Grid.SetRow(_xamlEditor, 1);
            rightGrid.Children.Add(_xamlEditor);

            var rowSplitter = new GridSplitter
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ResizeDirection = GridResizeDirection.Rows
            };
            IdeTheme.Bind(rowSplitter, Control.BackgroundProperty, IdeTheme.BorderKey);
            rightGrid.Children.Add(rowSplitter);
            Grid.SetRow(rightGrid.Children[rightGrid.Children.Count - 1], 2);

            var propHeader = new TextBlock
            {
                Text = "属性",
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(8, 6, 8, 4)
            };
            IdeTheme.Section(propHeader);
            Grid.SetRow(propHeader, 3);
            rightGrid.Children.Add(propHeader);

            // ---------- 位置与尺寸：PropertyGrid 只反射 CLR 属性，Canvas.Left/Top 这类附加属性
            // 它不会列出来，所以单独做一条编辑带，改完立刻回写画布与 XAML。 ----------
            _geomBar = BuildGeometryBar();
            Grid.SetRow(_geomBar, 4);
            rightGrid.Children.Add(_geomBar);

            _propertyGrid = new HandyControl.Controls.PropertyGrid
            {
                Margin = new Thickness(0),
                SelectedObject = null
            };
            // HandyControl 的 PropertyGrid 默认按系统语言本地化属性分类名和属性名。
            // 设计器需要"中文名(英文名)"格式：用 SelectedObjectChanged 后遍历视觉树改写属性标签。
            _propertyGrid.SelectedObjectChanged += (s, e) => Dispatcher.BeginInvoke(new Action(RenamePropertyGridLabels));
            ScrollViewer.SetVerticalScrollBarVisibility(_propertyGrid, ScrollBarVisibility.Auto);
            Grid.SetRow(_propertyGrid, 5);
            rightGrid.Children.Add(_propertyGrid);

            // 没选中控件时属性面板是一片空白，第一次用的人会以为这里坏了。
            // 选中/未选中二选一显示（不用叠在一起）：PropertyGrid 自己顶部有"搜/跳"过滤行，
            // 叠一层提示会正好压在那行上。
            _propertyHint = new TextBlock
            {
                Text = "在画布上点一个控件（或点左边「结构树」里的节点），\n这里会列出它的属性；改完自动同步到右侧 XAML。",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(12, 16, 12, 0),
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false
            };
            IdeTheme.ForeDim(_propertyHint);
            Panel.SetZIndex(_propertyHint, 5);
            Grid.SetRow(_propertyHint, 5);
            rightGrid.Children.Add(_propertyHint);
            // 初始没有选中项：先只显示提示
            _propertyGrid.Visibility = Visibility.Collapsed;

            body.Children.Add(rightGrid);
            Grid.SetColumn(rightGrid, 4);

            // ================= 状态栏（独占一行，不再压住其它内容） =================
            var statusBar = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(10, 4, 10, 4)
            };
            IdeTheme.Section(statusBar);
            _status = new TextBlock { Text = "就绪" };
            IdeTheme.Fore(_status);
            statusBar.Child = _status;
            Grid.SetRow(statusBar, 2);
            outer.Children.Add(statusBar);

            Content = outer;

            _xamlDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
            _xamlDebounce.Tick += (s, e) => { _xamlDebounce.Stop(); RenderXaml(_xamlEditor.Text); };

            foreach (string category in ToolCatalog.Categories)
            {
                _categoryList.Items.Add(category);
            }
            _categoryList.SelectedIndex = 0;

            KeyDown += OnWindowKeyDown;
            Loaded += (s, e) => LoadExample();
        }

        // ------------------------------------------------------------------
        // 工具栏
        // ------------------------------------------------------------------

        private UIElement BuildToolbar()
        {
            var bar = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 6, 8, 6)
            };
            IdeTheme.Section(bar);
            var panel = new WrapPanel { Orientation = Orientation.Horizontal };

            panel.Children.Add(ToolButton("重新生成 XAML", () =>
            {
                _xamlEditor.Text = BuildXaml();
                _status.Text = "已按画布重新生成 XAML。";
            }));
            panel.Children.Add(ToolButton("从 XAML 刷新画布", () => RenderXaml(_xamlEditor.Text)));
            panel.Children.Add(Separator());

            // 对齐：选 1 个 = 相对画布，选多个 = 对齐到这一组
            panel.Children.Add(ToolButton("左对齐", () => AlignSelection(AlignMode.Left)));
            panel.Children.Add(ToolButton("右对齐", () => AlignSelection(AlignMode.Right)));
            panel.Children.Add(ToolButton("水平居中", () => AlignSelection(AlignMode.CenterH)));
            panel.Children.Add(ToolButton("上对齐", () => AlignSelection(AlignMode.Top)));
            panel.Children.Add(ToolButton("下对齐", () => AlignSelection(AlignMode.Bottom)));
            panel.Children.Add(ToolButton("垂直居中", () => AlignSelection(AlignMode.CenterV)));
            panel.Children.Add(Separator());
            panel.Children.Add(ToolButton("水平等距", () => Distribute(true)));
            panel.Children.Add(ToolButton("垂直等距", () => Distribute(false)));
            panel.Children.Add(ToolButton("等宽", () => MatchSize(true)));
            panel.Children.Add(ToolButton("等高", () => MatchSize(false)));
            panel.Children.Add(Separator());

            panel.Children.Add(ToolButton("置顶", BringToFront));
            panel.Children.Add(ToolButton("置底", SendToBack));
            panel.Children.Add(ToolButton("上移一层", () => Reorder(1)));
            panel.Children.Add(ToolButton("下移一层", () => Reorder(-1)));
            panel.Children.Add(ToolButton("删除", RemoveSelected));
            panel.Children.Add(Separator());

            panel.Children.Add(ToolButton("打开 .xaml", OpenXamlFile));
            panel.Children.Add(ToolButton("保存 .xaml", SaveXamlFile));
            panel.Children.Add(ToolButton("在 IDE 中编辑", SendToIde));

            bar.Child = panel;
            return bar;
        }

        private static Border Separator()
        {
            var separator = new Border
            {
                Width = 1,
                Margin = new Thickness(8, 3, 8, 3)
            };
            IdeTheme.Section(separator);
            return separator;
        }

        private static Button ToolButton(string text, Action action)
        {
            var button = new Button
            {
                Content = text,
                Padding = new Thickness(10, 3, 10, 3),
                Margin = new Thickness(0, 0, 4, 0),
                MinHeight = 26
            };
            IdeTheme.Section(button);
            IdeTheme.Outline(button);
            button.Click += (s, e) => action();
            return button;
        }

        private static TextBlock SectionHeader(string text)
        {
            var block = new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(8, 6, 8, 6)
            };
            IdeTheme.Section(block);
            return block;
        }

        // ------------------------------------------------------------------
        // 工具箱
        // ------------------------------------------------------------------

        private sealed class ToolItem
        {
            public string Name;
            public string Category;
            public Func<FrameworkElement> Factory;
            public override string ToString() { return Name; }
        }

        /// <summary>控件目录：标准 WPF 控件 + HandyControl（反射探测，未安装则自动跳过）。</summary>
        private static class ToolCatalog
        {
            public static readonly List<string> Categories = new List<string> { "布局", "标准", "数据", "HandyControl", "全部" };

            public static List<ToolItem> Build(string category)
            {
                List<ToolItem> all = All();
                if (string.IsNullOrEmpty(category) || category == "全部")
                {
                    return all;
                }
                return all.Where(t => t.Category == category).ToList();
            }

            public static List<ToolItem> All()
            {
                List<ToolItem> list = new List<ToolItem>
                {
                    Item("布局", "Grid", () => new Grid { Width = 240, Height = 140, Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF8, 0xFA)) }),
                    Item("布局", "StackPanel", () => new StackPanel { Width = 180, Height = 120, Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF8, 0xFA)) }),
                    Item("布局", "WrapPanel", () => new WrapPanel { Width = 200, Height = 100, Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF8, 0xFA)) }),
                    Item("布局", "DockPanel", () => new DockPanel { Width = 200, Height = 120, Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF8, 0xFA)) }),
                    Item("布局", "Border", () => new Border { Width = 180, Height = 100, BorderBrush = new SolidColorBrush(Color.FromRgb(0xCC, 0xD2, 0xDA)), BorderThickness = new Thickness(1), Background = Brushes.White }),
                    Item("布局", "ScrollViewer", () => new ScrollViewer { Width = 200, Height = 120, Background = Brushes.White }),

                    Item("标准", "Button", () => new Button { Content = "Button", Width = 96, Height = 30 }),
                    Item("标准", "TextBox", () => new TextBox { Text = "Text", Width = 160, Height = 26 }),
                    Item("标准", "CheckBox", () => new CheckBox { Content = "CheckBox", Width = 110 }),
                    Item("标准", "RadioButton", () => new RadioButton { Content = "Radio", Width = 110 }),
                    Item("标准", "ComboBox", () => new ComboBox { Width = 140, Height = 26 }),
                    Item("标准", "ListBox", () => new ListBox { Width = 140, Height = 90 }),
                    Item("标准", "Slider", () => new Slider { Width = 160, Height = 24, Value = 40 }),
                    Item("标准", "ProgressBar", () => new ProgressBar { Width = 160, Height = 16, Value = 55 }),
                    Item("标准", "Label", () => new Label { Content = "Label" }),
                    Item("标准", "TextBlock", () => new TextBlock { Text = "文本", FontSize = 14 }),
                    Item("标准", "Image", () => new Image { Width = 80, Height = 80, Stretch = Stretch.Uniform }),
                    Item("标准", "PasswordBox", () => new PasswordBox { Width = 160, Height = 26 }),
                    Item("标准", "DatePicker", () => new DatePicker { Width = 140, Height = 26 }),
                    Item("标准", "TabControl", () => MakeTabControl()),
                    Item("标准", "GroupBox", () => new GroupBox { Header = "分组", Width = 200, Height = 120 }),

                    Item("数据", "DataGrid", () => new DataGrid { Width = 260, Height = 140, AutoGenerateColumns = true }),
                    Item("数据", "ListView", () => new ListView { Width = 200, Height = 120 }),
                    Item("数据", "TreeView", () => new TreeView { Width = 180, Height = 140 })
                };

                AddHandy(list, "Button", "HandyControl.Controls.Button", () =>
                {
                    var b = (Button)Activator.CreateInstance(HandyType("HandyControl.Controls.Button"));
                    b.Content = "hc Button"; b.Width = 110; b.Height = 30;
                    return b;
                });
                AddHandy(list, "TextBox", "HandyControl.Controls.TextBox", () =>
                {
                    var t = (TextBox)Activator.CreateInstance(HandyType("HandyControl.Controls.TextBox"));
                    t.Text = "hc Text"; t.Width = 160; t.Height = 26;
                    return t;
                });
                AddHandy(list, "CheckBox", "HandyControl.Controls.CheckBox", () =>
                {
                    var c = (CheckBox)Activator.CreateInstance(HandyType("HandyControl.Controls.CheckBox"));
                    c.Content = "hc Check";
                    return c;
                });
                AddHandy(list, "ToggleButton", "HandyControl.Controls.ToggleButton", () =>
                {
                    var c = (ToggleButton)Activator.CreateInstance(HandyType("HandyControl.Controls.ToggleButton"));
                    c.Content = "hc Toggle";
                    return c;
                });
                AddHandy(list, "ComboBox", "HandyControl.Controls.ComboBox", () =>
                {
                    var c = (ComboBox)Activator.CreateInstance(HandyType("HandyControl.Controls.ComboBox"));
                    c.Width = 140; c.Height = 26;
                    return c;
                });
                AddHandy(list, "ProgressBar", "HandyControl.Controls.ProgressBar", () =>
                {
                    var p = (ProgressBar)Activator.CreateInstance(HandyType("HandyControl.Controls.ProgressBar"));
                    p.Width = 160; p.Height = 16; p.Value = 55;
                    return p;
                });
                AddHandy(list, "PropertyGrid", "HandyControl.Controls.PropertyGrid", () =>
                {
                    var p = (HandyControl.Controls.PropertyGrid)Activator.CreateInstance(HandyType("HandyControl.Controls.PropertyGrid"));
                    p.Width = 240; p.Height = 160;
                    return p;
                });
                AddHandy(list, "Growl", "HandyControl.Controls.Growl", () =>
                {
                    var g = (FrameworkElement)Activator.CreateInstance(HandyType("HandyControl.Controls.Growl"));
                    g.Width = 200; g.Height = 60;
                    return g;
                });

                return list;
            }

            private static ToolItem Item(string category, string name, Func<FrameworkElement> factory)
            {
                return new ToolItem { Category = category, Name = name, Factory = factory };
            }

            private static Type HandyType(string fullName)
            {
                return Type.GetType(fullName + ", HandyControl");
            }

            private static void AddHandy(List<ToolItem> list, string name, string typeName, Func<FrameworkElement> factory)
            {
                try
                {
                    if (HandyType(typeName) != null)
                    {
                        list.Add(Item("HandyControl", name, factory));
                    }
                }
                catch
                {
                    // HandyControl 未部署时静默跳过，不影响设计器使用
                }
            }

            private static FrameworkElement MakeTabControl()
            {
                var tab = new TabControl { Width = 220, Height = 140 };
                tab.Items.Add(new TabItem { Header = "Tab 1", Content = new TextBlock { Text = "内容 1", Margin = new Thickness(8) } });
                tab.Items.Add(new TabItem { Header = "Tab 2", Content = new TextBlock { Text = "内容 2", Margin = new Thickness(8) } });
                return tab;
            }
        }

        private void FillToolbox()
        {
            string category = _categoryList.SelectedItem as string;
            _toolbox.ItemsSource = ToolCatalog.Build(category);
        }

        private void Toolbox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var item = _toolbox.SelectedItem as ToolItem;
            if (item == null || item.Factory == null)
            {
                return;
            }
            AddToCanvas(item.Factory());
        }

        private Point _toolboxDragStart;

        private void Toolbox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _toolboxDragStart = e.GetPosition(null);
        }

        private void Toolbox_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }
            Point now = e.GetPosition(null);
            if (Math.Abs(now.X - _toolboxDragStart.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(now.Y - _toolboxDragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }
            var item = _toolbox.SelectedItem as ToolItem;
            if (item == null)
            {
                return;
            }
            try
            {
                DragDrop.DoDragDrop(_toolbox, item, DragDropEffects.Copy);
            }
            catch
            {
                // 拖放被取消时忽略
            }
        }

        protected override void OnDrop(DragEventArgs e)
        {
            base.OnDrop(e);
            var item = e.Data.GetData(typeof(ToolItem)) as ToolItem;
            if (item == null || item.Factory == null)
            {
                return;
            }
            Point pos = e.GetPosition(_canvas);
            FrameworkElement element = item.Factory();
            Canvas.SetLeft(element, Math.Max(0, pos.X - 20));
            Canvas.SetTop(element, Math.Max(0, pos.Y - 12));
            AttachElement(element);
            e.Handled = true;
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e);
            e.Effects = e.Data.GetDataPresent(typeof(ToolItem)) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void AddToCanvas(FrameworkElement element)
        {
            int count = CountElements();
            Canvas.SetLeft(element, 30 + (count % 6) * 22);
            Canvas.SetTop(element, 40 + (count % 8) * 20);
            AttachElement(element);
        }

        private int CountElements()
        {
            return _canvas.Children.OfType<FrameworkElement>()
                .Count(c => c != _emptyHint && !_selectionAdorners.ContainsValue(c as Border));
        }

        private void AttachElement(FrameworkElement element)
        {
            _canvas.Children.Add(element);
            _emptyHint.Visibility = Visibility.Collapsed;
            HookElement(element);
            Select(element);
            RefreshStructure();
            RefreshXamlFromCanvas();
        }

        /// <summary>
        /// 给画布上的控件挂"选中 + 拖动"。
        ///
        /// 必须用 **Preview**MouseLeftButtonDown，不能用 MouseLeftButtonDown：
        /// TextBox / Button / CheckBox / ComboBox 这些控件在自己的类处理器里就把
        /// MouseLeftButtonDown 标记成 Handled（要定位光标、触发 Click），
        /// 普通 += 注册的 handler 根本收不到 —— 表现就是"点文本框不出属性面板"。
        /// Preview 是隧道阶段，元素先于内部拿到事件，顺手把 Handled 设掉，
        /// 顺便也阻止了在设计器里误输入文字/误触发按钮。
        /// </summary>
        private void HookElement(FrameworkElement element)
        {
            element.PreviewMouseLeftButtonDown += Element_PreviewMouseLeftButtonDown;
        }

        private void Element_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var element = sender as FrameworkElement;
            if (element == null)
            {
                return;
            }
            // Ctrl / Shift 点选 = 加选（多选后才能"对齐到彼此"，而不是只能贴画布边）
            bool additive = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;
            Select(element, additive);
            _dragStart = e.GetPosition(_canvas);
            _dragOrigins.Clear();
            foreach (FrameworkElement item in _selection)
            {
                double left = Canvas.GetLeft(item);
                double top = Canvas.GetTop(item);
                _dragOrigins[item] = new Point(double.IsNaN(left) ? 0 : left, double.IsNaN(top) ? 0 : top);
            }
            _dragging = true;
            // 捕获到画布：拖到窗口任意位置都能收到 MouseMove / MouseUp，
            // 也避免鼠标移出控件后拖动"断掉"。
            _canvas.CaptureMouse();
            e.Handled = true;
        }

        // ------------------------------------------------------------------
        // 选中 / 拖动
        // ------------------------------------------------------------------

        private void Canvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == _canvas)
            {
                Select(null);
            }
        }

        private void Canvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            _dragging = false;
            if (_canvas.IsMouseCaptured)
            {
                _canvas.ReleaseMouseCapture();
            }
        }

        private void Canvas_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging || _selection.Count == 0 || e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }
            Point pos = e.GetPosition(_canvas);
            double dx = pos.X - _dragStart.X;
            double dy = pos.Y - _dragStart.Y;
            foreach (FrameworkElement item in _selection)
            {
                Point origin;
                if (!_dragOrigins.TryGetValue(item, out origin))
                {
                    continue;
                }
                Canvas.SetLeft(item, Math.Max(0, origin.X + dx));
                Canvas.SetTop(item, Math.Max(0, origin.Y + dy));
            }
            SyncAdorn();
            SyncGeometryBar();
            UpdateSelectionInfo();
            if (!_xamlDebounce.IsEnabled)
            {
                _xamlDebounce.Start();
            }
            else
            {
                _xamlDebounce.Stop();
                _xamlDebounce.Start();
            }
        }

        private readonly Dictionary<FrameworkElement, Border> _selectionAdorners = new Dictionary<FrameworkElement, Border>();

        private void Select(FrameworkElement element, bool additive = false)
        {
            if (!additive)
            {
                ClearAdorners();
                _selection.Clear();
                if (element != null)
                {
                    _selection.Add(element);
                }
            }
            else if (element != null)
            {
                if (_selection.Remove(element))
                {
                    RemoveAdorn(element);
                }
                else
                {
                    _selection.Add(element);
                }
            }

            // 主选中 = 最后点的那个；属性面板 / 位置尺寸条都针对它
            _selected = element != null ? element : _selection.LastOrDefault();
            foreach (FrameworkElement item in _selection)
            {
                EnsureAdorn(item);
            }

            if (_selected != null)
            {
                _propertyGrid.SelectedObject = _selected;
                _dragging = false;
                SyncGeometryBar();
            }
            else
            {
                _propertyGrid.SelectedObject = null;
                SyncGeometryBar();
            }
            if (_propertyHint != null)
            {
                ShowPropertyPanelUI(_selected != null);
            }
            SyncAdorn();
            UpdateSelectionInfo();
        }

        private void EnsureAdorn(FrameworkElement element)
        {
            if (element == null || _selectionAdorners.ContainsKey(element))
            {
                return;
            }
            // 选中框用一个独立的 Border 盖在元素上方，避免改控件自身的 BorderBrush 污染生成的 XAML
            var adorn = new Border
            {
                BorderThickness = new Thickness(2),
                IsHitTestVisible = false
            };
            IdeTheme.Bind(adorn, Border.BorderBrushProperty, IdeTheme.AccentKey);
            Panel.SetZIndex(adorn, 9999);
            _canvas.Children.Add(adorn);
            _selectionAdorners[element] = adorn;
        }

        private void RemoveAdorn(FrameworkElement element)
        {
            Border adorn;
            if (element != null && _selectionAdorners.TryGetValue(element, out adorn))
            {
                _canvas.Children.Remove(adorn);
                _selectionAdorners.Remove(element);
            }
        }

        private void ClearAdorners()
        {
            foreach (Border adorn in _selectionAdorners.Values)
            {
                _canvas.Children.Remove(adorn);
            }
            _selectionAdorners.Clear();
        }

        /// <summary>
        /// 选中框跟随元素的位置与尺寸。
        /// 原来只在 Select 那一刻算一次，而那一刻布局往往还没跑完（ActualWidth=0），
        /// 框会缩成一个 4px 的小点；拖动时也完全不跟着走。统一收在这里，多选时逐个同步。
        /// </summary>
        private void SyncAdorn()
        {
            foreach (KeyValuePair<FrameworkElement, Border> pair in _selectionAdorners)
            {
                FrameworkElement element = pair.Key;
                Border adorn = pair.Value;
                double width = element.Width;
                if (double.IsNaN(width) || width <= 0)
                {
                    width = element.ActualWidth;
                }
                double height = element.Height;
                if (double.IsNaN(height) || height <= 0)
                {
                    height = element.ActualHeight;
                }
                double left = Canvas.GetLeft(element);
                double top = Canvas.GetTop(element);
                if (double.IsNaN(left)) left = 0;
                if (double.IsNaN(top)) top = 0;
                adorn.Width = Math.Max(2, width) + 4;
                adorn.Height = Math.Max(2, height) + 4;
                Canvas.SetLeft(adorn, Math.Max(0, left - 2));
                Canvas.SetTop(adorn, Math.Max(0, top - 2));
            }
        }

        /// <summary>位置/尺寸编辑带的构造。</summary>
        private FrameworkElement BuildGeometryBar()
        {
            var bar = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 1),
                Padding = new Thickness(8, 5, 8, 5)
            };
            IdeTheme.Section(bar);

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _geomX = CreateGeomBox("X", "Canvas.Left", 0, row);
            _geomY = CreateGeomBox("Y", "Canvas.Top", 2, row);
            _geomW = CreateGeomBox("W", "Width", 4, row);
            _geomH = CreateGeomBox("H", "Height", 6, row);
            bar.Child = row;
            return bar;
        }

        /// <summary>一个"标签 + 输入框"，回车或失焦时写回画布。</summary>
        private TextBox CreateGeomBox(string label, string tip, int column, Grid row)
        {
            var labelBlock = new TextBlock
            {
                Text = label,
                Margin = new Thickness(column == 0 ? 0 : 8, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            IdeTheme.ForeDim(labelBlock);
            DockPanel.SetDock(labelBlock, Dock.Left);

            var box = new TextBox
            {
                MinWidth = 46,
                Height = 24,
                ToolTip = tip,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(3, 0, 3, 0)
            };
            IdeTheme.Input(box);
            box.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    ApplyGeometry();
                    e.Handled = true;
                }
            };
            box.LostFocus += (s, e) => ApplyGeometry();

            var host = new DockPanel { LastChildFill = true, Margin = new Thickness(0) };
            host.Children.Add(labelBlock);
            host.Children.Add(box);
            Grid.SetColumn(host, column);
            row.Children.Add(host);
            return box;
        }

        /// <summary>用选中元素的值刷新 X/Y/W/H。</summary>
        private void SyncGeometryBar()
        {
            if (_geomBar == null || _geomX == null)
            {
                return;
            }
            _geomBar.Visibility = _selected != null ? Visibility.Visible : Visibility.Collapsed;
            if (_selected == null)
            {
                return;
            }
            double left = Canvas.GetLeft(_selected);
            double top = Canvas.GetTop(_selected);
            double width = _selected.Width;
            double height = _selected.Height;
            if (double.IsNaN(width) || width <= 0) width = _selected.ActualWidth;
            if (double.IsNaN(height) || height <= 0) height = _selected.ActualHeight;
            _geomX.Text = (double.IsNaN(left) ? 0 : left).ToString("0");
            _geomY.Text = (double.IsNaN(top) ? 0 : top).ToString("0");
            _geomW.Text = width.ToString("0");
            _geomH.Text = height.ToString("0");
        }

        /// <summary>把 X/Y/W/H 输入框的值写回选中元素，并同步 XAML。</summary>
        private void ApplyGeometry()
        {
            if (_selected == null)
            {
                return;
            }
            double value;
            if (double.TryParse(_geomX.Text, out value)) Canvas.SetLeft(_selected, Math.Max(0, value));
            if (double.TryParse(_geomY.Text, out value)) Canvas.SetTop(_selected, Math.Max(0, value));
            if (double.TryParse(_geomW.Text, out value) && value > 0) _selected.Width = value;
            if (double.TryParse(_geomH.Text, out value) && value > 0) _selected.Height = value;
            SyncAdorn();
            UpdateSelectionInfo();
            RefreshXamlFromCanvas();
        }

        /// <summary>属性面板与"未选中"提示二选一显示（叠在一起会压住 PropertyGrid 的过滤行）。</summary>
        private void ShowPropertyPanelUI(bool hasSelection)
        {
            if (_propertyGrid != null)
            {
                _propertyGrid.Visibility = hasSelection ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_geomBar != null)
            {
                // 没选中时这条 X/Y/W/H 编辑带也没有意义
                _geomBar.Visibility = hasSelection ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_propertyHint != null)
            {
                _propertyHint.Visibility = hasSelection ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        /// <summary>
        /// PropertyGrid 渲染后遍历视觉树，把属性名 TextBlock 改成"中文名(英文名)"格式。
        /// 不依赖 HandyControl 内部 API（ConfigHelper / PropertyResolver 在 3.5.1 不存在），
        /// 直接在视觉树里找 TextBlock 并按对照表重写。
        /// </summary>
        private void RenamePropertyGridLabels()
        {
            if (_propertyGrid == null || _selected == null) return;
            // 给 PropertyGrid 一帧时间完成布局
            _propertyGrid.UpdateLayout();
            RenameLabelsInVisual(_propertyGrid);
        }

        /// <summary>递归遍历视觉树，把 TextBlock 的文本按 WPF 属性中英对照表改成"中文名(英文名)"。</summary>
        private static void RenameLabelsInVisual(DependencyObject root)
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                TextBlock tb = child as TextBlock;
                if (tb != null && !string.IsNullOrEmpty(tb.Text))
                {
                    string formatted;
                    if (WpfAttrNames.TryFormat(tb.Text, out formatted))
                    {
                        tb.Text = formatted;
                    }
                }
                // 分组标题也改
                if (child is TextBlock)
                {
                    string formatted;
                    if (WpfAttrNames.TryFormatCategory((child as TextBlock).Text, out formatted))
                    {
                        (child as TextBlock).Text = formatted;
                    }
                }
                RenameLabelsInVisual(child);
            }
        }

        private void UpdateSelectionInfo()
        {
            if (_selectionInfo == null)
            {
                return;
            }
            if (_selected == null)
            {
                _selectionInfo.Text = "未选中控件";
                return;
            }
            double left = Canvas.GetLeft(_selected);
            double top = Canvas.GetTop(_selected);
            string prefix = _selection.Count > 1 ? "已选 " + _selection.Count + " 个 · " : string.Empty;
            _selectionInfo.Text = prefix + string.Format("{0}    X={1:0}  Y={2:0}  W={3:0}  H={4:0}",
                _selected.GetType().Name,
                double.IsNaN(left) ? 0 : left,
                double.IsNaN(top) ? 0 : top,
                ElemW(_selected),
                ElemH(_selected));
        }

        private void Structure_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            var item = e.NewValue as TreeViewItem;
            if (item != null && item.Tag is FrameworkElement element)
            {
                Select(element);
            }
        }

        private void RefreshStructure()
        {
            _structure.Items.Clear();
            foreach (FrameworkElement element in _canvas.Children.OfType<FrameworkElement>())
            {
                if (element == _emptyHint || _selectionAdorners.ContainsValue(element as Border))
                {
                    continue;
                }
                var node = new TreeViewItem
                {
                    Header = ElementLabel(element),
                    Tag = element,
                    IsExpanded = true
                };
                foreach (FrameworkElement child in ChildrenOf(element))
                {
                    node.Items.Add(new TreeViewItem { Header = ElementLabel(child), Tag = child });
                }
                _structure.Items.Add(node);
            }
        }

        private static IEnumerable<FrameworkElement> ChildrenOf(FrameworkElement element)
        {
            if (element is Panel panel)
            {
                return panel.Children.OfType<FrameworkElement>();
            }
            if (element is ContentControl content && content.Content is FrameworkElement child)
            {
                return new[] { child };
            }
            if (element is Border border && border.Child is FrameworkElement borderChild)
            {
                return new[] { borderChild };
            }
            return Enumerable.Empty<FrameworkElement>();
        }

        private static string ElementLabel(FrameworkElement element)
        {
            string name = element.Name;
            string label = element.GetType().Name;
            if (!string.IsNullOrEmpty(name))
            {
                label += "  (" + name + ")";
            }
            if (element is ContentControl content && content.Content is string text && text.Length > 0)
            {
                label += "  \"" + (text.Length > 16 ? text.Substring(0, 16) + "…" : text) + "\"";
            }
            return label;
        }

        // ------------------------------------------------------------------
        // 操作
        // ------------------------------------------------------------------

        private enum AlignMode { Left, Right, CenterH, Top, Bottom, CenterV }

        private static double ElemW(FrameworkElement element)
        {
            return !double.IsNaN(element.Width) && element.Width > 0 ? element.Width : element.ActualWidth;
        }

        private static double ElemH(FrameworkElement element)
        {
            return !double.IsNaN(element.Height) && element.Height > 0 ? element.Height : element.ActualHeight;
        }

        private static double ElemLeft(FrameworkElement element)
        {
            double value = Canvas.GetLeft(element);
            return double.IsNaN(value) ? 0 : value;
        }

        private static double ElemTop(FrameworkElement element)
        {
            double value = Canvas.GetTop(element);
            return double.IsNaN(value) ? 0 : value;
        }

        /// <summary>
        /// 对齐：选中一个 → 相对画布对齐；选中多个 → 对齐到这一组的边界
        /// （以前不管选几个都只是"挪到 x=16"，既不是对齐也没法排多个控件）。
        /// </summary>
        private void AlignSelection(AlignMode mode)
        {
            var targets = new List<FrameworkElement>(_selection);
            if (targets.Count == 0)
            {
                _status.Text = "先选中控件再对齐（Ctrl+点击可多选）。";
                return;
            }
            bool single = targets.Count == 1;
            double groupLeft = targets.Min(ElemLeft);
            double groupTop = targets.Min(ElemTop);
            double groupRight = targets.Max(t => ElemLeft(t) + ElemW(t));
            double groupBottom = targets.Max(t => ElemTop(t) + ElemH(t));

            foreach (FrameworkElement element in targets)
            {
                double width = ElemW(element);
                double height = ElemH(element);
                switch (mode)
                {
                    case AlignMode.Left:
                        Canvas.SetLeft(element, single ? 0 : groupLeft);
                        break;
                    case AlignMode.Right:
                        Canvas.SetLeft(element, single ? Math.Max(0, _canvas.Width - width) : groupRight - width);
                        break;
                    case AlignMode.CenterH:
                        Canvas.SetLeft(element, single
                            ? Math.Max(0, Math.Round((_canvas.Width - width) / 2))
                            : Math.Round((groupLeft + groupRight - width) / 2));
                        break;
                    case AlignMode.Top:
                        Canvas.SetTop(element, single ? 0 : groupTop);
                        break;
                    case AlignMode.Bottom:
                        Canvas.SetTop(element, single ? Math.Max(0, _canvas.Height - height) : groupBottom - height);
                        break;
                    case AlignMode.CenterV:
                        Canvas.SetTop(element, single
                            ? Math.Max(0, Math.Round((_canvas.Height - height) / 2))
                            : Math.Round((groupTop + groupBottom - height) / 2));
                        break;
                }
            }
            SyncAdorn();
            SyncGeometryBar();
            UpdateSelectionInfo();
            RefreshXamlFromCanvas();
            _status.Text = (single ? "已相对画布" : "已把 " + targets.Count + " 个控件")
                + (mode == AlignMode.Left ? "左对齐" : mode == AlignMode.Right ? "右对齐"
                : mode == AlignMode.CenterH ? "水平居中" : mode == AlignMode.Top ? "上对齐"
                : mode == AlignMode.Bottom ? "下对齐" : "垂直居中") + "。";
        }

        /// <summary>等距分布：按实际尺寸算间隙，两端贴住原范围（不是写死的 42px）。</summary>
        private void Distribute(bool horizontal)
        {
            var targets = _selection.Count > 2
                ? new List<FrameworkElement>(_selection)
                : _canvas.Children.OfType<FrameworkElement>()
                    .Where(c => c != _emptyHint && !_selectionAdorners.ContainsValue(c as Border))
                    .ToList();
            if (targets.Count < 2)
            {
                _status.Text = "至少需要两个控件才能等距分布。";
                return;
            }
            if (horizontal)
            {
                targets = targets.OrderBy(ElemLeft).ToList();
                double start = ElemLeft(targets[0]);
                double end = ElemLeft(targets[targets.Count - 1]) + ElemW(targets[targets.Count - 1]);
                double used = targets.Sum(ElemW);
                double gap = targets.Count > 1 ? (end - start - used) / (targets.Count - 1) : 0;
                if (gap < 0) gap = 0;
                double cursor = start;
                foreach (FrameworkElement element in targets)
                {
                    Canvas.SetLeft(element, Math.Round(cursor));
                    cursor += ElemW(element) + gap;
                }
            }
            else
            {
                targets = targets.OrderBy(ElemTop).ToList();
                double start = ElemTop(targets[0]);
                double end = ElemTop(targets[targets.Count - 1]) + ElemH(targets[targets.Count - 1]);
                double used = targets.Sum(ElemH);
                double gap = targets.Count > 1 ? (end - start - used) / (targets.Count - 1) : 0;
                if (gap < 0) gap = 0;
                double cursor = start;
                foreach (FrameworkElement element in targets)
                {
                    Canvas.SetTop(element, Math.Round(cursor));
                    cursor += ElemH(element) + gap;
                }
            }
            SyncAdorn();
            SyncGeometryBar();
            RefreshXamlFromCanvas();
            _status.Text = "已" + (horizontal ? "水平" : "垂直") + "等距排列 " + targets.Count + " 个控件。";
        }

        /// <summary>统一宽度 / 高度（以第一个选中的为准）。</summary>
        private void MatchSize(bool width)
        {
            if (_selection.Count < 2)
            {
                _status.Text = "等宽/等高需要先多选（Ctrl+点击）。";
                return;
            }
            FrameworkElement reference = _selection[0];
            foreach (FrameworkElement element in _selection)
            {
                if (width)
                {
                    element.Width = ElemW(reference);
                }
                else
                {
                    element.Height = ElemH(reference);
                }
            }
            SyncAdorn();
            SyncGeometryBar();
            RefreshXamlFromCanvas();
            _status.Text = "已" + (width ? "等宽" : "等高") + "（基准：" + reference.GetType().Name + "）。";
        }

        private bool IsRealElement(object child)
        {
            var element = child as FrameworkElement;
            return element != null
                && !ReferenceEquals(element, _emptyHint)
                && !_selectionAdorners.ContainsValue(element as Border);
        }

        private void Reorder(int direction)
        {
            if (_selected == null)
            {
                return;
            }
            int index = _canvas.Children.IndexOf(_selected);
            if (index < 0)
            {
                return;
            }
            int target = index + direction;
            // 选中框和空态提示也在 Children 里，跨过它们才算"换一层"
            while (target >= 0 && target < _canvas.Children.Count && !IsRealElement(_canvas.Children[target]))
            {
                target += direction;
            }
            if (target < 0 || target >= _canvas.Children.Count)
            {
                return;
            }
            _canvas.Children.RemoveAt(index);
            _canvas.Children.Insert(target > index ? target - 1 : target, _selected);
            RefreshStructure();
            RefreshXamlFromCanvas();
            _status.Text = direction > 0 ? "上移一层。" : "下移一层。";
        }

        private void BringToFront()
        {
            if (_selected == null)
            {
                return;
            }
            _canvas.Children.Remove(_selected);
            _canvas.Children.Add(_selected);
            RefreshStructure();
            RefreshXamlFromCanvas();
            _status.Text = "已置顶。";
        }

        private void SendToBack()
        {
            if (_selected == null)
            {
                return;
            }
            _canvas.Children.Remove(_selected);
            _canvas.Children.Insert(0, _selected);
            RefreshStructure();
            RefreshXamlFromCanvas();
            _status.Text = "已置底。";
        }

        private void RemoveSelected()
        {
            if (_selection.Count == 0 && _selected == null)
            {
                return;
            }
            foreach (FrameworkElement element in new List<FrameworkElement>(_selection))
            {
                RemoveAdorn(element);
                _canvas.Children.Remove(element);
            }
            if (_selected != null && !_selection.Contains(_selected))
            {
                RemoveAdorn(_selected);
                _canvas.Children.Remove(_selected);
            }
            _selection.Clear();
            _selected = null;
            _propertyGrid.SelectedObject = null;
            if (_propertyHint != null)
            {
                ShowPropertyPanelUI(false);
            }
            _emptyHint.Visibility = CountElements() == 0 ? Visibility.Visible : Visibility.Collapsed;
            RefreshStructure();
            RefreshXamlFromCanvas();
            UpdateSelectionInfo();
            _status.Text = "已删除选中控件。";
        }

        private void SyncAdorner()
        {
            SyncAdorn();
            UpdateSelectionInfo();
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (_selected == null)
            {
                return;
            }
            if (e.Key == Key.Delete)
            {
                RemoveSelected();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Escape)
            {
                Select(null);
                e.Handled = true;
                return;
            }
            double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 1;
            double dx = 0;
            double dy = 0;
            switch (e.Key)
            {
                case Key.Left: dx = -step; break;
                case Key.Right: dx = step; break;
                case Key.Up: dy = -step; break;
                case Key.Down: dy = step; break;
                default: return;
            }
            // 多选时整体平移；碰到画布左/上边就一起停，避免把间距挤变形
            foreach (FrameworkElement element in _selection)
            {
                if (ElemLeft(element) + dx < 0) dx = -ElemLeft(element);
                if (ElemTop(element) + dy < 0) dy = -ElemTop(element);
            }
            foreach (FrameworkElement element in _selection)
            {
                Canvas.SetLeft(element, ElemLeft(element) + dx);
                Canvas.SetTop(element, ElemTop(element) + dy);
            }
            SyncAdorn();
            SyncGeometryBar();
            UpdateSelectionInfo();
            RefreshXamlFromCanvas();
            e.Handled = true;
        }

        /// <summary>
        /// 从工程树 / 菜单直接打开一个 .xaml 文件（不弹选择框）。
        /// 双击树里的 .xaml 就走这里 —— 这是"双击 xaml 打开可视化编辑器"的落点。
        /// </summary>
        public void LoadFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                _status.Text = "文件不存在: " + path;
                return;
            }
            try
            {
                _filePath = path;
                _xamlEditor.Text = File.ReadAllText(path);
                RenderXaml(_xamlEditor.Text);
                _status.Text = "已打开 " + path;
                Title = "XAML 设计器 — " + Path.GetFileName(path);
            }
            catch (Exception ex)
            {
                _status.Text = "打开失败: " + ex.Message;
            }
        }

        /// <summary>
        /// 自动化：模拟"用鼠标点一下画布上某个类型的控件"，返回诊断字符串。
        /// 走的是真实的 Preview 事件通道，能验证 HookElement 是否真的挂上、
        /// 以及属性面板有没有跟着填（这正是"点 TextBox 不出属性"的回归点）。
        /// </summary>
        internal string AutomationClick(string typeName)
        {
            FrameworkElement target = _canvas.Children.OfType<FrameworkElement>()
                .FirstOrDefault(x => !ReferenceEquals(x, _emptyHint)
                    && !_selectionAdorners.ContainsValue(x as Border)
                    && (string.IsNullOrEmpty(typeName)
                        || string.Equals(x.GetType().Name, typeName, StringComparison.OrdinalIgnoreCase)));
            if (target == null)
            {
                return "NOTFOUND " + typeName;
            }
            var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
            };
            target.RaiseEvent(args);
            bool selected = ReferenceEquals(_propertyGrid.SelectedObject, target);
            bool panelVisible = _propertyGrid.Visibility == Visibility.Visible;
            string adornInfo = "none";
            Border adorn;
            if (_selectionAdorners.TryGetValue(target, out adorn))
            {
                adornInfo = string.Format("w={0:0} h={1:0} left={2:0} top={3:0} vis={4} z={5} brush={6}",
                    adorn.Width, adorn.Height, Canvas.GetLeft(adorn), Canvas.GetTop(adorn), adorn.Visibility,
                    Panel.GetZIndex(adorn),
                    adorn.BorderBrush == null ? "null" : adorn.BorderBrush.ToString());
            }
            return string.Format("{0} handled={1} selected={2} panel={3} object={4} adorn=[{5}] selection={6} info=\"{7}\"",
                target.GetType().Name, args.Handled, selected, panelVisible ? "visible" : "hidden",
                _propertyGrid.SelectedObject != null ? _propertyGrid.SelectedObject.GetType().Name : "null",
                adornInfo, _selection.Count, _selectionInfo.Text);
        }

        private void OpenXamlFile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "XAML (*.xaml)|*.xaml|所有文件|*.*" };            if (dlg.ShowDialog(this) == true)
            {
                try
                {
                    _filePath = dlg.FileName;
                    _xamlEditor.Text = File.ReadAllText(dlg.FileName);
                    RenderXaml(_xamlEditor.Text);
                    _status.Text = "已打开 " + dlg.FileName;
                    Title = "XAML 设计器 — " + Path.GetFileName(dlg.FileName);
                }
                catch (Exception ex)
                {
                    _status.Text = "打开失败: " + ex.Message;
                }
            }
        }

        private void SaveXamlFile()
        {
            if (!string.IsNullOrEmpty(_filePath))
            {
                try
                {
                    File.WriteAllText(_filePath, _xamlEditor.Text, new UTF8Encoding(false));
                    _status.Text = "已保存 " + _filePath;
                }
                catch (Exception ex)
                {
                    _status.Text = "保存失败: " + ex.Message;
                }
                return;
            }
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "XAML (*.xaml)|*.xaml",
                FileName = "Design.xaml"
            };
            if (dlg.ShowDialog(this) == true)
            {
                try
                {
                    File.WriteAllText(dlg.FileName, _xamlEditor.Text, new UTF8Encoding(false));
                    _status.Text = "已保存 " + dlg.FileName;
                }
                catch (Exception ex)
                {
                    _status.Text = "保存失败: " + ex.Message;
                }
            }
        }

        /// <summary>把当前 XAML 交给主 IDE 的编辑器继续改（设计器只负责画布局）。</summary>
        private void SendToIde()
        {
            try
            {
                var main = Application.Current != null ? Application.Current.MainWindow as MainWindow : null;
                if (main == null)
                {
                    _status.Text = "未找到主窗口，已复制到剪贴板。";
                    Clipboard.SetText(_xamlEditor.Text);
                    return;
                }
                main.OpenDocumentText(
                    (_status.Text.StartsWith("已打开 ") ? System.IO.Path.GetFileName(_status.Text.Substring(4)) : "Design") + ".xaml",
                    _xamlEditor.Text,
                    "XAML");
                _status.Text = "已在主 IDE 中打开。";
            }
            catch (Exception ex)
            {
                _status.Text = "发送失败: " + ex.Message;
            }
        }

        // ------------------------------------------------------------------
        // XAML 生成 / 反向渲染
        // ------------------------------------------------------------------

        private void RefreshXamlFromCanvas()
        {
            _syncing = true;
            try
            {
                _xamlEditor.Text = BuildXaml();
            }
            finally
            {
                _syncing = false;
            }
        }

        private string BuildXaml()
        {
            var sb = new StringBuilder();
            sb.AppendLine("<!-- 由 XAML 设计器生成：改动此文本会在画布实时重渲染 -->");
            sb.AppendLine("<Canvas xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"");
            sb.AppendLine("        xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"");
            sb.AppendLine("        xmlns:hc=\"https://handyorg.github.io/handycontrol\"");
            sb.AppendLine("        Width=\"" + (int)_canvas.Width + "\" Height=\"" + (int)_canvas.Height + "\">");

            foreach (FrameworkElement child in _canvas.Children.OfType<FrameworkElement>())
            {
                if (child == _emptyHint || _selectionAdorners.ContainsValue(child as Border))
                {
                    continue;
                }
                string xaml = XamlWriter.Save(child);
                xaml = xaml.Replace("xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" ", string.Empty);
                sb.Append("    ").AppendLine(xaml);
            }
            sb.AppendLine("</Canvas>");
            return sb.ToString();
        }

        /// <summary>
        /// 设计器只要视觉树。带 x:Class 的 XAML 会让 XamlReader 去匹配真实类型，
        /// 报「指定的类名称 xxx 与实际类型 yyy 不匹配」，所以先把这个指令剥掉。
        /// </summary>
        private static string PrepareDesignerXaml(string xaml)
        {
            return Regex.Replace(xaml, "\\s+x:Class\\s*=\\s*\"[^\"]*\"", string.Empty);
        }

        /// <summary>
        /// 带事件处理器的 XAML（`Click="Btn_Click"`）在 XamlReader 里会报
        /// 「无法从文本"Btn_Click"创建"Click"」—— 因为处理器在 code-behind 里。
        ///
        /// 不靠解析报错文字（中英文/引号形态都不一样），直接读 XamlParseException 的
        /// LineNumber / LinePosition，把那一处属性整条剥掉再重试；剥不掉才如实抛出。
        /// </summary>
        private static object ParseForDesigner(string xaml, out int strippedCount)
        {
            strippedCount = 0;
            string text = PrepareDesignerXaml(xaml);
            for (int attempt = 0; attempt <= 60; attempt++)
            {
                try
                {
                    return XamlReader.Parse(text);
                }
                catch (Exception ex)
                {
                    XamlParseException detail = FindParseDetail(ex);
                    if (detail == null || detail.LineNumber <= 0)
                    {
                        throw;
                    }
                    string next = StripAttributeAt(text, detail.LineNumber, detail.LinePosition);
                    if (next == null || string.Equals(next, text, StringComparison.Ordinal))
                    {
                        throw;   // 定位不到就别在同一个错误上死循环
                    }
                    text = next;
                    strippedCount++;
                }
            }
            throw new InvalidOperationException("事件处理器超过 60 处，已放弃解析");
        }

        private static XamlParseException FindParseDetail(Exception ex)
        {
            for (Exception current = ex; current != null; current = current.InnerException)
            {
                XamlParseException xamlError = current as XamlParseException;
                if (xamlError != null && xamlError.LineNumber > 0)
                {
                    return xamlError;
                }
            }
            return null;
        }

        /// <summary>把第 line 行第 column 列那个 `Name="value"` 属性整条删掉（连带前面的空白）。</summary>
        private static string StripAttributeAt(string text, int line, int column)
        {
            if (line <= 0 || column <= 0)
            {
                return null;
            }
            int index = 0;
            for (int current = 1; current < line; current++)
            {
                int newline = text.IndexOf('\n', index);
                if (newline < 0)
                {
                    return null;
                }
                index = newline + 1;
            }
            int position = index + column - 1;
            if (position >= text.Length)
            {
                return null;
            }
            int equals = text.IndexOf('=', position);
            if (equals < 0 || equals - position > 80)
            {
                return null;
            }
            int nameStart = equals;
            while (nameStart > 0)
            {
                char previous = text[nameStart - 1];
                if (char.IsLetterOrDigit(previous) || previous == ':' || previous == '.' || previous == '_')
                {
                    nameStart--;
                }
                else
                {
                    break;
                }
            }
            int quote = equals + 1;
            while (quote < text.Length && char.IsWhiteSpace(text[quote]))
            {
                quote++;
            }
            if (quote >= text.Length || text[quote] != '"')
            {
                return null;
            }
            int close = text.IndexOf('"', quote + 1);
            if (close < 0)
            {
                return null;
            }
            int start = nameStart;
            while (start > 0 && (text[start - 1] == ' ' || text[start - 1] == '\t'))
            {
                start--;
            }
            return text.Substring(0, start) + text.Substring(close + 1);
        }

        private void RenderXaml(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
            {
                return;
            }
            try
            {
                int strippedEvents;
                object parsed = ParseForDesigner(xaml, out strippedEvents);
                string rootNote = null;
                Panel panel = parsed as Panel;
                if (panel == null)
                {
                    // 工程里的 xaml 根元素常常是 Window / UserControl：
                    // 设计器不关心窗口外壳（标题栏/尺寸），直接把它的内容当画布内容。
                    ContentControl shell = parsed as ContentControl;
                    if (shell != null)
                    {
                        panel = shell.Content as Panel;
                        if (panel == null && shell.Content is UIElement)
                        {
                            var wrapper = new Canvas();
                            wrapper.Children.Add((UIElement)shell.Content);
                            panel = wrapper;
                        }
                        if (panel != null)
                        {
                            rootNote = "根元素是 " + parsed.GetType().Name + "，已取其内容作为画布（窗口外壳不参与设计）";
                        }
                    }
                }
                if (panel == null)
                {
                    _status.Text = "根元素需要是 Canvas/Grid 等面板，当前是 " + (parsed != null ? parsed.GetType().Name : "null");
                    return;
                }
                _syncing = true;
                try
                {
                    // 保留提示文字，清掉其余元素
                    var keep = new List<UIElement>();
                    foreach (UIElement child in _canvas.Children)
                    {
                        if (child == _emptyHint)
                        {
                            keep.Add(child);
                        }
                    }
                    _canvas.Children.Clear();
                    _selectionAdorners.Clear();
                    _selection.Clear();
                    _selected = null;
                    foreach (UIElement child in keep)
                    {
                        _canvas.Children.Add(child);
                    }

                    // Grid/StackPanel/DockPanel 里的控件没有 Canvas.Left/Top。
                    // 旧版按 16px 阶梯落位，结果整棵界面叠成一团；
                    // 现在按各自期望高度**纵向顺排**，至少能看出有哪几块区域。
                    double flowTop = 24;
                    double flowLeft = 24;
                    // 先收成列表并从解析出来的面板里摘下来：直接往新父级加会报
                    // “指定的元素已经是另一个元素的逻辑子元素”
                    var parsedChildren = new List<FrameworkElement>();
                    foreach (object child in panel.Children)
                    {
                        var element = child as FrameworkElement;
                        if (element != null)
                        {
                            parsedChildren.Add(element);
                        }
                    }
                    panel.Children.Clear();

                    foreach (FrameworkElement element in parsedChildren)
                    {
                        if (panel is Canvas)
                        {
                            // 已经是 Canvas 子元素，坐标随 XAML 带过来
                        }
                        else if (double.IsNaN(Canvas.GetLeft(element)))
                        {
                            double height = element.DesiredSize.Height;
                            if (double.IsNaN(height) || height <= 0)
                            {
                                height = 28;
                            }
                            Canvas.SetLeft(element, flowLeft);
                            Canvas.SetTop(element, flowTop);
                            flowTop += height + 8;
                        }
                        HookElement(element);
                        _canvas.Children.Add(element);
                    }
                    _emptyHint.Visibility = CountElements() == 0 ? Visibility.Visible : Visibility.Collapsed;
                }
                finally
                {
                    _syncing = false;
                }
                RefreshStructure();
                _selected = null;
                _propertyGrid.SelectedObject = null;
                UpdateSelectionInfo();
                string note = rootNote == null ? string.Empty : rootNote + " · ";
                if (strippedEvents > 0)
                {
                    note += "已忽略 " + strippedEvents + " 处事件处理器（设计器里点了不执行代码） · ";
                }
                _status.Text = note + "✓ XAML 已同步到设计画布";
            }
            catch (Exception ex)
            {
                _status.Text = "XAML 解析失败: " + ex.Message;
            }
        }

        private void LoadExample()
        {
            _xamlEditor.Text =
                "<!-- 设计器示例：左侧双击控件，或直接改这段 XAML -->\n" +
                "<Canvas xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n" +
                "        xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n" +
                "        xmlns:hc=\"https://handyorg.github.io/handycontrol\"\n" +
                "        Width=\"700\" Height=\"500\">\n" +
                "    <TextBlock Text=\"登录\" FontSize=\"22\" FontWeight=\"Bold\" Canvas.Left=\"32\" Canvas.Top=\"24\"/>\n" +
                "    <TextBox Text=\"用户名\" Width=\"220\" Height=\"28\" Canvas.Left=\"32\" Canvas.Top=\"66\"/>\n" +
                "    <PasswordBox Width=\"220\" Height=\"28\" Canvas.Left=\"32\" Canvas.Top=\"104\"/>\n" +
                "    <Button Content=\"登录\" Width=\"100\" Height=\"32\" Canvas.Left=\"32\" Canvas.Top=\"146\"/>\n" +
                "</Canvas>";
            RenderXaml(_xamlEditor.Text);
        }
    }

    /// <summary>
    /// WPF 属性名中英对照表。把 PropertyGrid 视觉树里的英文属性名转成"中文名(英文名)"格式。
    /// 不依赖 HandyControl 内部 API，直接在视觉树里改 TextBlock.Text。
    /// 同时把 HandyControl 的英文分类名（Appearance / Layout 等）也做中文化。
    /// </summary>
    public static class WpfAttrNames
    {
        private static readonly Dictionary<string, string> Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // 布局
            { "Width", "宽度" }, { "Height", "高度" }, { "MinWidth", "最小宽度" }, { "MinHeight", "最小高度" },
            { "MaxWidth", "最大宽度" }, { "MaxHeight", "最大高度" }, { "ActualWidth", "实际宽度" }, { "ActualHeight", "实际高度" },
            { "Margin", "外边距" }, { "Padding", "内边距" }, { "HorizontalAlignment", "水平对齐" },
            { "VerticalAlignment", "垂直对齐" }, { "HorizontalContentAlignment", "内容水平对齐" },
            { "VerticalContentAlignment", "内容垂直对齐" },
            // 外观
            { "Background", "背景" }, { "Foreground", "前景" }, { "BorderBrush", "边框画刷" },
            { "BorderThickness", "边框粗细" }, { "CornerRadius", "圆角" }, { "Opacity", "不透明度" },
            { "Visibility", "可见性" }, { "IsEnabled", "可用" }, { "IsVisible", "是否可见" },
            { "Cursor", "光标" }, { "Clip", "裁剪" }, { "ClipToBounds", "裁剪到边界" },
            { "SnapsToDevicePixels", "像素对齐" }, { "UseLayoutRounding", "布局圆整" },
            { "Effect", "特效" }, { "OpacityMask", "不透明蒙版" }, { "RenderTransform", "渲染变换" },
            { "RenderTransformOrigin", "变换原点" }, { "LayoutTransform", "布局变换" },
            // 文本
            { "Content", "内容" }, { "Text", "文本" }, { "Header", "标题" }, { "Title", "标题" },
            { "FontFamily", "字体" }, { "FontSize", "字号" }, { "FontWeight", "字重" },
            { "FontStyle", "字体样式" }, { "FontStretch", "字体拉伸" }, { "TextWrapping", "文本换行" },
            { "TextTrimming", "文本裁剪" }, { "TextAlignment", "文本对齐" }, { "TextDecorations", "文本装饰" },
            { "FlowDirection", "流向" }, { "LineHeight", "行高" }, { "LineStackingStrategy", "行堆叠策略" },
            { "MaxLineCount", "最大行数" },
            // 交互
            { "IsChecked", "是否选中" }, { "IsThreeState", "三态" }, { "IsPressed", "是否按下" },
            { "IsFocused", "是否聚焦" }, { "Focusable", "可聚焦" }, { "IsTabStop", "Tab 停止" },
            { "TabIndex", "Tab 序号" }, { "IsMouseOver", "鼠标悬停" }, { "IsKeyboardFocused", "键盘聚焦" },
            { "IsReadOnly", "只读" }, { "IsHitTestVisible", "命中测试可见" }, { "AllowDrop", "允许拖放" },
            { "ContextMenu", "上下文菜单" }, { "ToolTip", "工具提示" },
            // 行为
            { "IsExpanded", "是否展开" }, { "IsSelected", "是否选中" }, { "IsMouseCaptured", "鼠标捕获" },
            { "Name", "名称" }, { "Tag", "标记" }, { "DataContext", "数据上下文" },
            { "Style", "样式" }, { "Resources", "资源" }, { "Triggers", "触发器" },
            // 输入
            { "MaxLength", "最大长度" }, { "CharacterCasing", "大小写" }, { "CaretBrush", "光标画刷" },
            { "SelectionBrush", "选区画刷" }, { "SelectionTextBrush", "选区文本画刷" },
            { "SelectionOpacity", "选区不透明度" }, { "CaretIndex", "光标位置" },
            { "AcceptsReturn", "接受回车" }, { "AcceptsTab", "接受 Tab" }, { "IsReadOnlyCaretVisible", "只读光标可见" },
            { "VerticalScrollBarVisibility", "垂直滚动条" },
            { "HorizontalScrollBarVisibility", "水平滚动条" },
            // 数值
            { "Value", "值" }, { "Minimum", "最小值" }, { "Maximum", "最大值" },
            { "SmallChange", "小变化量" }, { "LargeChange", "大变化量" }, { "TickFrequency", "刻度频率" },
            { "Orientation", "方向" }, { "IsDirectionReversed", "反转方向" }, { "Delay", "延迟" },
            { "Interval", "间隔" }, { "IsSnapToTickEnabled", "吸附刻度" }, { "AutoReverse", "自动反转" },
            { "RepeatBehavior", "重复行为" }, { "Speed", "速度" }, { "FillBehavior", "填充行为" },
            // 列表
            { "ItemsSource", "数据源" }, { "SelectedIndex", "选中索引" }, { "SelectedItem", "选中项" },
            { "SelectedValue", "选中值" }, { "SelectedValuePath", "选中值路径" },
            { "DisplayMemberPath", "显示成员路径" }, { "IsSynchronizedWithCurrentItem", "同步当前项" },
            { "ItemsPanel", "项面板" }, { "ItemTemplate", "项模板" }, { "ItemContainerStyle", "项容器样式" },
            { "AlternationCount", "交替计数" }, { "CanUserSortColumns", "允许排序列" },
            { "CanUserReorderColumns", "允许重排列" }, { "CanUserResizeColumns", "允许调整列宽" },
            { "HeadersVisibility", "表头可见性" }, { "GridLinesVisibility", "网格线可见性" },
            { "RowHeight", "行高" }, { "ColumnHeaderHeight", "列头高" }, { "AutoGenerateColumns", "自动生成列" },
            // 杂项
            { "InputScope", "输入范围" }, { "IsManipulationEnabled", "操作启用" },
            { "Uid", "唯一标识" }, { "Language", "语言" },
        };

        /// <summary>HandyControl PropertyGrid 英文分类名 → 中文。</summary>
        private static readonly Dictionary<string, string> CategoryMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Appearance", "外观" }, { "Layout", "布局" }, { "Text", "文本" },
            { "Interaction", "交互" }, { "Behavior", "行为" }, { "Input", "输入" },
            { "List", "列表" }, { "Misc", "杂项" }, { "Data", "数据" },
            { "Common", "常用" }, { "Other", "其他" },
        };

        /// <summary>尝试把英文属性名格式化为"中文名(英文名)"。返回 false 表示不在对照表中。</summary>
        public static bool TryFormat(string englishName, out string formatted)
        {
            formatted = null;
            if (string.IsNullOrEmpty(englishName)) return false;
            // 已经格式化过的跳过
            if (englishName.Contains("(") && englishName.Contains(")")) return false;
            string cn;
            if (Map.TryGetValue(englishName, out cn))
            {
                formatted = cn + "(" + englishName + ")";
                return true;
            }
            return false;
        }

        /// <summary>尝试把英文分类名翻译成中文。返回 false 表示不在对照表中。</summary>
        public static bool TryFormatCategory(string name, out string formatted)
        {
            formatted = null;
            if (string.IsNullOrEmpty(name)) return false;
            string cn;
            if (CategoryMap.TryGetValue(name, out cn))
            {
                formatted = cn;
                return true;
            }
            return false;
        }
    }
}
