using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FreePressIde.Editing;
using FreePressIde.Features;
using FreePressIde.Themes;

namespace FreePressIde.Dcl
{
    /// <summary>属性表格的一行：直接读写 <see cref="DclAttribute"/>，改完通知设计器同步源码。</summary>
    public sealed class DclAttrRow : INotifyPropertyChanged
    {
        private readonly DclAttribute _attribute;
        private readonly Action _changed;

        /// <summary>DCL 属性名中英对照表（渲染和编辑共用，写回源码时用英文名）。</summary>
        private static readonly Dictionary<string, string> AttrNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "label", "标签" },
            { "key", "键名" },
            { "value", "初始值" },
            { "width", "宽度" },
            { "height", "高度" },
            { "edit_width", "编辑框宽度" },
            { "min_value", "最小值" },
            { "max_value", "最大值" },
            { "is_default", "默认按钮" },
            { "is_cancel", "取消按钮" },
            { "is_enabled", "可用" },
            { "fixed_width", "固定宽度" },
            { "fixed_height", "固定高度" },
            { "alignment", "对齐" },
            { "aspect_ratio", "纵横比" },
            { "children_alignment", "子项对齐" },
            { "color", "颜色" },
            { "action", "动作" },
            { "allow_accept", "允许回车确认" },
            { "initial_focus", "初始焦点" },
            { "mnemonic", "助记符" },
            { "multiple_select", "允许多选" },
            { "list", "列表值" },
            { "tabs", "制表位" },
            { "small_increment", "小步进" },
            { "big_increment", "大步进" },
            { "layout", "布局" },
        };

        /// <summary>把 DCL 英文属性名转成"中文名(英文名)"格式。</summary>
        private static string FormatAttrName(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            string cn;
            if (AttrNames.TryGetValue(name, out cn))
            {
                return cn + "(" + name + ")";
            }
            return name;
        }

        /// <summary>从"中文名(英文名)"或纯英文名中解析出英文名（写回源码用）。</summary>
        private static string ParseAttrName(string display)
        {
            if (string.IsNullOrEmpty(display)) return display;
            int open = display.LastIndexOf('(');
            int close = display.LastIndexOf(')');
            if (open >= 0 && close > open)
            {
                return display.Substring(open + 1, close - open - 1).Trim();
            }
            return display.Trim();
        }

        public DclAttrRow(DclAttribute attribute, Action changed)
        {
            _attribute = attribute;
            _changed = changed;
        }

        public DclAttribute Attribute
        {
            get { return _attribute; }
        }

        /// <summary>显示名：中文名(英文名)。</summary>
        public string Name
        {
            get { return FormatAttrName(_attribute.Name); }
            set
            {
                // 用户在 DataGrid 里编辑后，从"中文名(英文名)"解析出英文名
                string name = ParseAttrName(value ?? string.Empty);
                if (name.Length == 0 || string.Equals(name, _attribute.Name, StringComparison.Ordinal))
                {
                    return;
                }
                _attribute.Name = name;
                Raise("Name");
                if (_changed != null)
                {
                    _changed();
                }
            }
        }

        public string Value
        {
            get
            {
                if (_attribute.IsFlag)
                {
                    return "（开关属性，删除即关闭）";
                }
                return _attribute.Value ?? string.Empty;
            }
            set
            {
                string text = value ?? string.Empty;
                if (_attribute.IsFlag)
                {
                    // 开关属性不能直接编辑值，用户应在属性名里控制
                    return;
                }
                int number;
                bool flag;
                bool isLiteral = !_attribute.IsString
                    || int.TryParse(text, out number)
                    || bool.TryParse(text, out flag);
                _attribute.Value = text;
                if (!isLiteral)
                {
                    _attribute.IsString = true;
                }
                Raise("Value");
                Raise("Note");
                if (_changed != null)
                {
                    _changed();
                }
            }
        }

        public string Note
        {
            get
            {
                if (_attribute.IsFlag)
                {
                    return "开关";
                }
                return _attribute.IsString ? "字符串" : "字面量";
            }
        }

        private void Raise(string name)
        {
            if (PropertyChanged != null)
            {
                PropertyChanged(this, new PropertyChangedEventArgs(name));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    /// <summary>
    /// DCL 可视化设计器。
    ///
    /// 三栏：工具箱 / 设计画布 + 结构树 / DCL 源码 + 属性表。
    /// 画布是"DCL 布局的忠实还原"（row/column 流式布局），不是自由拖拽画布 ——
    /// DCL 本身没有绝对坐标，硬做自由画布会生成 AutoCAD 不认的 DCL。
    /// 拖放只决定"挂到哪个容器下"，控件顺序由结构树控制。
    /// </summary>
    public sealed class DclDesignerWindow : Window
    {
        private DclDocument _document = new DclDocument();
        private DclTile _current;
        private DclTile _selected;
        private string _path;

        // 从 .lsp 提取内嵌 DCL 时记住来源，保存才能写回 lsp 而不是覆盖成 .dcl
        private List<EmbeddedDcl> _embeddedParts;
        private string _embeddedLispPath;

        private readonly ListBox _categoryList;
        private readonly ListBox _toolbox;
        private readonly TreeView _structure;
        private readonly Border _canvasHost;
        private readonly ScrollViewer _canvasScroll;
        private readonly ICSharpCode.AvalonEdit.TextEditor _source;
        private readonly DataGrid _attributes;
        private readonly TextBlock _attrEmpty;
        private ComboBox _dialogPicker;
        private ComboBox _zoomBox;
        private readonly TextBlock _status;
        private readonly TextBlock _selectionInfo;
        private readonly DispatcherTimer _debounce;

        private bool _syncing;
        private Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public DclDesignerWindow()
            : this(DclTileTypes.DemoSource(), null)
        {
        }

        public DclDesignerWindow(string source, string filePath)
        {
            _path = filePath;
            Title = "DCL 设计器 — 可视化编辑 / 实时预览 / 从 LISP 提取内嵌对话框";
            Width = 1500;
            Height = 900;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            Grid outer = new Grid();
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            outer.Children.Add(BuildToolbar());

            // ---------- 主体三栏 ----------
            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(226), MinWidth = 170 });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 280 });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400), MinWidth = 260 });
            Grid.SetRow(body, 1);
            outer.Children.Add(body);

            // 左：工具箱（上）+ 结构树（下）
            Grid left = new Grid();
            IdeTheme.FillPanel(left);
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) });
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
            body.Children.Add(left);

            Grid toolPanel = new Grid();
            IdeTheme.FillPanel(toolPanel);
            toolPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            toolPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            toolPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            toolPanel.Children.Add(SectionHeader("工具箱 · 双击或拖到画布"));

            _categoryList = new ListBox
            {
                Height = 96,
                Margin = new Thickness(6, 0, 6, 4),
                BorderThickness = new Thickness(1)
            };
            IdeTheme.List(_categoryList);
            _categoryList.SelectionChanged += (s, e) => FillToolbox();
            Grid.SetRow(_categoryList, 1);
            toolPanel.Children.Add(_categoryList);

            _toolbox = new ListBox { Margin = new Thickness(6, 0, 6, 6) };
            IdeTheme.List(_toolbox);
            _toolbox.MouseDoubleClick += (s, e) => AddSelectedTool();
            _toolbox.PreviewMouseLeftButtonDown += Toolbox_MouseDown;
            _toolbox.PreviewMouseMove += Toolbox_MouseMove;
            Grid.SetRow(_toolbox, 2);
            toolPanel.Children.Add(_toolbox);
            left.Children.Add(toolPanel);

            GridSplitter leftSplitter = new GridSplitter
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                ResizeDirection = GridResizeDirection.Rows
            };
            IdeTheme.Bind(leftSplitter, Control.BackgroundProperty, IdeTheme.BorderKey);
            Grid.SetRow(leftSplitter, 1);
            left.Children.Add(leftSplitter);

            Grid structurePanel = new Grid();
            IdeTheme.FillPanel(structurePanel);
            structurePanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            structurePanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            structurePanel.Children.Add(SectionHeader("结构树 · DCL 层级"));
            _structure = new TreeView { Margin = new Thickness(6, 0, 6, 6) };
            IdeTheme.FillPanel(_structure);
            _structure.SelectedItemChanged += Structure_Selected;
            Grid.SetRow(_structure, 1);
            structurePanel.Children.Add(_structure);
            Grid.SetRow(structurePanel, 2);
            left.Children.Add(structurePanel);

            // 中：画布
            Grid canvasPanel = new Grid();
            IdeTheme.FillPanel(canvasPanel);
            canvasPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            canvasPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Border canvasBar = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 4, 8, 4)
            };
            IdeTheme.Section(canvasBar);
            DockPanel canvasBarDock = new DockPanel { LastChildFill = true };
            _selectionInfo = new TextBlock
            {
                Text = "未选中控件",
                VerticalAlignment = VerticalAlignment.Center
            };
            IdeTheme.ForeDim(_selectionInfo);
            canvasBarDock.Children.Add(_selectionInfo);
            canvasBar.Child = canvasBarDock;
            canvasPanel.Children.Add(canvasBar);

            _canvasHost = new Border
            {
                Background = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(24),
                AllowDrop = true,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 14,
                    ShadowDepth = 3,
                    Opacity = 0.16
                }
            };
            _canvasHost.Drop += CanvasHost_Drop;
            _canvasHost.DragOver += (s, e) =>
            {
                e.Effects = e.Data.GetDataPresent(typeof(DclTileKind)) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };

            _canvasScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _canvasHost,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(0)
            };
            IdeTheme.Bind(_canvasScroll, Control.BackgroundProperty, IdeTheme.BackgroundKey);
            Grid.SetRow(_canvasScroll, 1);
            canvasPanel.Children.Add(_canvasScroll);
            Grid.SetColumn(canvasPanel, 2);
            body.Children.Add(canvasPanel);

            body.Children.Add(Splitter(1));
            body.Children.Add(Splitter(3));

            // 右：源码（上）+ 属性（下）
            Grid right = new Grid();
            IdeTheme.FillPanel(right);
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(250), MinHeight = 100 });

            right.Children.Add(SectionHeader("DCL 源码 · 改动 600ms 后同步到画布"));

            _source = new ICSharpCode.AvalonEdit.TextEditor
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12.5,
                ShowLineNumbers = true,
                WordWrap = false
            };
            if (ThemeManager.Instance != null)
            {
                ThemeManager.Instance.TrackEditor(_source);
                Closed += (s, e) => ThemeManager.Instance.UntrackEditor(_source);
            }
            if (CodeEditor.ExtensionGrammar != null)
            {
                string language;
                _source.SyntaxHighlighting = CodeEditor.ExtensionGrammar(".dcl", out language);
            }
            _source.TextChanged += (s, e) =>
            {
                if (_syncing)
                {
                    return;
                }
                _debounce.Stop();
                _debounce.Start();
            };
            Grid.SetRow(_source, 1);
            right.Children.Add(_source);

            GridSplitter rightSplitter = new GridSplitter
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ResizeDirection = GridResizeDirection.Rows
            };
            IdeTheme.Bind(rightSplitter, Control.BackgroundProperty, IdeTheme.BorderKey);
            Grid.SetRow(rightSplitter, 2);
            right.Children.Add(rightSplitter);

            DockPanel attrHeader = new DockPanel();
            IdeTheme.FillPanel(attrHeader);
            IdeTheme.Bind(attrHeader, Panel.BackgroundProperty, IdeTheme.SectionKey);
            TextBlock attrTitle = new TextBlock
            {
                Text = "属性（双击值单元格编辑）",
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(8, 6, 8, 4)
            };
            IdeTheme.Fore(attrTitle);
            attrHeader.Children.Add(attrTitle);
            StackPanel attrButtons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            attrButtons.Children.Add(MiniButton("添加", AddAttribute));
            attrButtons.Children.Add(MiniButton("删除", RemoveAttribute));
            attrHeader.Children.Add(attrButtons);
            Grid.SetRow(attrHeader, 3);
            right.Children.Add(attrHeader);

            _attributes = new DataGrid
            {
                AutoGenerateColumns = false,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                RowHeight = 24,
                FontSize = 12
            };
            _attributes.Columns.Add(new DataGridTextColumn
            {
                Header = "属性",
                Binding = new Binding("Name") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
                Width = 180
            });
            _attributes.Columns.Add(new DataGridTextColumn
            {
                Header = "值",
                Binding = new Binding("Value") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });
            _attributes.Columns.Add(new DataGridTextColumn
            {
                Header = "类型",
                Binding = new Binding("Note"),
                IsReadOnly = true,
                Width = 62
            });
            Grid.SetRow(_attributes, 4);
            right.Children.Add(_attributes);

            // 属性表为空时的说明（没有空态的列表一定会被当成 bug 报上来）
            _attrEmpty = new TextBlock
            {
                Text = "在画布上点一个控件，这里会列出它的 属性 / 值 / 类型；双击值单元格可直接改。",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(12, 10, 12, 0),
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false
            };
            IdeTheme.ForeDim(_attrEmpty);
            Grid.SetRow(_attrEmpty, 4);
            right.Children.Add(_attrEmpty);
            // DataGrid 的列头不会自己继承隐式样式（它内部有一套默认表头样式），
            // 深色主题下表头会变成浅灰、字也发灰。显式取应用级样式挂上去。
            Style dataGridStyle = Application.Current != null
                ? Application.Current.TryFindResource(typeof(DataGrid)) as Style : null;
            Style headerStyle = Application.Current != null
                ? Application.Current.TryFindResource(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader)) as Style : null;
            Style cellStyle = Application.Current != null
                ? Application.Current.TryFindResource(typeof(DataGridCell)) as Style : null;
            Style rowStyle = Application.Current != null
                ? Application.Current.TryFindResource(typeof(DataGridRow)) as Style : null;
            if (dataGridStyle != null) _attributes.Style = dataGridStyle;
            if (headerStyle != null) _attributes.ColumnHeaderStyle = headerStyle;
            if (cellStyle != null) _attributes.CellStyle = cellStyle;
            if (rowStyle != null) _attributes.RowStyle = rowStyle;

            Grid.SetColumn(right, 4);
            body.Children.Add(right);

            // ---------- 状态栏 ----------
            Border statusBar = new Border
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

            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _debounce.Tick += (s, e) =>
            {
                _debounce.Stop();
                ParseFromSource();
            };

            foreach (string category in DclTileTypes.Categories)
            {
                _categoryList.Items.Add(category);
            }
            _categoryList.SelectedIndex = 0;

            KeyDown += OnKeyDown;
            Loaded += (s, e) => LoadSource(source, filePath, true);
        }

        // ------------------------------------------------------------------
        // 工具栏
        // ------------------------------------------------------------------

        private UIElement BuildToolbar()
        {
            Border bar = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 6, 8, 6)
            };
            IdeTheme.Section(bar);
            WrapPanel panel = new WrapPanel { Orientation = Orientation.Horizontal };

            panel.Children.Add(SmallLabel("对话框："));
            _dialogPicker = new ComboBox { Width = 180, Margin = new Thickness(0, 0, 8, 0), MinHeight = 26 };
            panel.Children.Add(_dialogPicker);

            panel.Children.Add(SmallLabel("缩放："));
            _zoomBox = new ComboBox { Width = 84, Margin = new Thickness(0, 0, 10, 0), MinHeight = 26 };
            _zoomBox.Items.Add("75%");
            _zoomBox.Items.Add("100%");
            _zoomBox.Items.Add("125%");
            _zoomBox.Items.Add("150%");
            _zoomBox.SelectedIndex = 1;
            _zoomBox.SelectionChanged += (s, e) => RenderCanvas();
            panel.Children.Add(_zoomBox);

            panel.Children.Add(ToolButton("新建…", NewFromTemplate));
            panel.Children.Add(ToolButton("打开 .dcl…", OpenDcl));
            panel.Children.Add(ToolButton("保存", () => SaveDcl(false)));
            panel.Children.Add(ToolButton("另存为…", () => SaveDcl(true)));
            panel.Children.Add(Separator());
            panel.Children.Add(ToolButton("从 LISP 提取…", ExtractFromLisp));
            panel.Children.Add(ToolButton("重新生成源码", () => { SyncSource(); RenderCanvas(); }));
            panel.Children.Add(Separator());
            panel.Children.Add(ToolButton("上移", () => MoveSelected(-1)));
            panel.Children.Add(ToolButton("下移", () => MoveSelected(1)));
            panel.Children.Add(ToolButton("包一层行", () => WrapSelected("row")));
            panel.Children.Add(ToolButton("包一层分组列", () => WrapSelected("boxed_column")));
            panel.Children.Add(ToolButton("移出容器", UnwrapSelected));
            panel.Children.Add(ToolButton("删除", DeleteSelected));
            panel.Children.Add(Separator());
            panel.Children.Add(ToolButton("预览对话框", Preview));
            panel.Children.Add(ToolButton("在 IDE 中编辑", SendToIde));
            panel.Children.Add(Separator());
            panel.Children.Add(ToolButton("转 FDCL 源码…", () => ExportConverted("fdcl")));
            panel.Children.Add(ToolButton("转 XAML 源码…", () => ExportConverted("xaml")));
            panel.Children.Add(ToolButton("结构检查", CheckStructure));
            panel.Children.Add(ToolButton("历史版本…", ShowVersionHistory));

            bar.Child = panel;
            return bar;
        }

        private static TextBlock SmallLabel(string text)
        {
            TextBlock label = new TextBlock
            {
                Text = text,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            };
            IdeTheme.Fore(label);
            return label;
        }

        private static Border Separator()
        {
            Border separator = new Border
            {
                Width = 1,
                Margin = new Thickness(8, 3, 8, 3)
            };
            IdeTheme.Section(separator);
            return separator;
        }

        private static GridSplitter Splitter(int column)
        {
            GridSplitter splitter = new GridSplitter
            {
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            IdeTheme.Bind(splitter, Control.BackgroundProperty, IdeTheme.BorderKey);
            Grid.SetColumn(splitter, column);
            return splitter;
        }

        private static Button ToolButton(string text, Action action)
        {
            Button button = new Button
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

        private static Button MiniButton(string text, Action action)
        {
            Button button = new Button
            {
                Content = text,
                Padding = new Thickness(8, 1, 8, 1),
                Margin = new Thickness(4, 2, 0, 2),
                MinHeight = 22,
                FontSize = 11
            };
            IdeTheme.Section(button);
            IdeTheme.Outline(button);
            button.Click += (s, e) => action();
            return button;
        }

        private static TextBlock SectionHeader(string text)
        {
            TextBlock block = new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(8, 6, 8, 6)
            };
            IdeTheme.Section(block);
            return block;
        }

        // ------------------------------------------------------------------
        // 载入 / 解析 / 同步
        // ------------------------------------------------------------------

        /// <summary>
        /// 记住"这份 DCL 是从哪个 .lsp 的哪几段提取出来的"。
        /// 保存时据此写回 lsp；不设这个，保存只会写一个独立 .dcl 文件。
        /// </summary>
        public void SetEmbeddedSource(string lispPath, List<EmbeddedDcl> parts)
        {
            _embeddedLispPath = string.IsNullOrEmpty(lispPath) ? null : lispPath;
            _embeddedParts = parts != null && parts.Count > 0 ? parts : null;
        }

        /// <summary>当前内容是不是从 lsp 内嵌段载入的。</summary>
        public bool IsEmbeddedFromLisp
        {
            get
            {
                return _embeddedParts != null && !string.IsNullOrEmpty(_embeddedLispPath)
                    && DclExtractor.LooksLikeLisp(_embeddedLispPath);
            }
        }

        /// <summary>外部（主窗口、预览窗口）调用的载入入口。</summary>
        public void LoadSource(string source, string filePath, bool keepSelection)
        {
            _path = filePath;
            string error;
            DclDocument document;
            if (!DclParser.TryParse(source ?? string.Empty, out document, out error))
            {
                _status.Text = "DCL 解析失败：" + error;
                FreePressIde.Diagnostics.DiagnosticHub.Report(new FreePressIde.Editing.Diagnostic
                {
                    Severity = FreePressIde.Editing.MarkerSeverity.Error,
                    Language = FreePressIde.Diagnostics.DiagnosticLanguages.Dcl,
                    Host = "AutoCAD",
                    Phase = "构建",
                    FilePath = filePath ?? string.Empty,
                    Source = string.IsNullOrEmpty(filePath) ? "DCL" : filePath,
                    Code = "DCL001",
                    Message = error ?? "DCL 解析失败",
                    Origin = "DCL 解析器"
                });
                _syncing = true;
                try
                {
                    _source.Text = source ?? string.Empty;
                }
                finally
                {
                    _syncing = false;
                }
                if (_document.Dialogs.Count == 0)
                {
                    // 首次载入就失败：把 JSON 式的原文留在编辑器里，等用户自己修
                    _document = new DclDocument();
                }
                return;
            }
            string keepName = keepSelection && _current != null ? _current.Name : null;
            _document = document;
            _syncing = true;
            try
            {
                _source.Text = source ?? document.ToSource();
            }
            finally
            {
                _syncing = false;
            }
            _current = string.IsNullOrEmpty(keepName) ? document.Dialogs[0] : document.FindDialog(keepName);
            _selected = null;
            _values = DclRenderer.CollectValues(_current ?? document.Dialogs[0]);
            RefreshDialogPicker();
            RefreshStructure();
            RenderCanvas();
            RefreshAttributes();
            UpdateTitle();
            _status.Text = "已载入 " + document.Dialogs.Count + " 个 dialog"
                + (string.IsNullOrEmpty(filePath) ? string.Empty : " · " + System.IO.Path.GetFileName(filePath));
        }

        private void ParseFromSource()
        {
            DclDocument document;
            string error;
            if (!DclParser.TryParse(_source.Text, out document, out error))
            {
                _status.Text = "源码解析失败：" + error;
                FreePressIde.Diagnostics.DiagnosticHub.Report(new FreePressIde.Editing.Diagnostic
                {
                    Severity = FreePressIde.Editing.MarkerSeverity.Error,
                    Language = FreePressIde.Diagnostics.DiagnosticLanguages.Dcl,
                    Host = "AutoCAD",
                    Phase = "构建",
                    FilePath = _path ?? string.Empty,
                    Source = string.IsNullOrEmpty(_path) ? "DCL" : _path,
                    Code = "DCL001",
                    Message = error ?? "DCL 解析失败",
                    Origin = "DCL 解析器"
                });
                return;
            }
            string keepName = _current != null ? _current.Name : null;
            _document = document;
            _current = string.IsNullOrEmpty(keepName) ? document.Dialogs[0] : document.FindDialog(keepName);
            if (_current == null)
            {
                _current = document.Dialogs[0];
            }
            _values = _values.Count > 0 ? _values : DclRenderer.CollectValues(_current);
            RefreshDialogPicker();
            RefreshStructure();
            RenderCanvas();
            RefreshAttributes();
            _status.Text = "✓ 源码已同步到画布";
        }

        private void SyncSource()
        {
            _syncing = true;
            try
            {
                _source.Text = _document.ToSource();
            }
            finally
            {
                _syncing = false;
            }
        }

        private void RefreshDialogPicker()
        {
            DclTile keep = _current;
            _dialogPicker.SelectionChanged -= DialogPickerGuard;
            _dialogPicker.Items.Clear();
            for (int i = 0; i < _document.Dialogs.Count; i++)
            {
                _dialogPicker.Items.Add(_document.Dialogs[i]);
            }
            if (keep != null && _dialogPicker.Items.Contains(keep))
            {
                _dialogPicker.SelectedItem = keep;
            }
            else if (_dialogPicker.Items.Count > 0)
            {
                _dialogPicker.SelectedIndex = 0;
            }
            _dialogPicker.SelectionChanged += DialogPickerGuard;
        }

        private void DialogPickerGuard(object sender, SelectionChangedEventArgs e)
        {
            DclTile tile = _dialogPicker.SelectedItem as DclTile;
            if (tile == null || ReferenceEquals(tile, _current))
            {
                return;
            }
            _current = tile;
            _selected = null;
            _values = DclRenderer.CollectValues(_current);
            RefreshStructure();
            RenderCanvas();
            RefreshAttributes();
        }

        // ------------------------------------------------------------------
        // 工具箱
        // ------------------------------------------------------------------

        private void FillToolbox()
        {
            string category = _categoryList.SelectedItem as string;
            _toolbox.ItemsSource = DclTileTypes.ByCategory(category);
        }

        private Point _toolboxDown;

        private void Toolbox_MouseDown(object sender, MouseButtonEventArgs e)
        {
            _toolboxDown = e.GetPosition(null);
        }

        private void Toolbox_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }
            Point now = e.GetPosition(null);
            if (Math.Abs(now.X - _toolboxDown.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(now.Y - _toolboxDown.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }
            DclTileKind kind = _toolbox.SelectedItem as DclTileKind;
            if (kind == null)
            {
                return;
            }
            try
            {
                DragDrop.DoDragDrop(_toolbox, kind, DragDropEffects.Copy);
            }
            catch
            {
                // 拖放取消
            }
        }

        private void AddSelectedTool()
        {
            DclTileKind kind = _toolbox.SelectedItem as DclTileKind;
            if (kind == null)
            {
                return;
            }
            AddTile(kind.Type, null);
        }

        private void CanvasHost_Drop(object sender, DragEventArgs e)
        {
            DclTileKind kind = e.Data.GetData(typeof(DclTileKind)) as DclTileKind;
            if (kind == null)
            {
                return;
            }
            DclTile target = FindTileAt(e.GetPosition(_canvasHost));
            AddTile(kind.Type, target);
            e.Handled = true;
        }

        private DclTile FindTileAt(Point point)
        {
            try
            {
                HitTestResult hit = VisualTreeHelper.HitTest(_canvasHost, point);
                DependencyObject obj = hit != null ? hit.VisualHit : null;
                while (obj != null)
                {
                    FrameworkElement element = obj as FrameworkElement;
                    if (element != null && element.Tag is DclTile tile)
                    {
                        return tile;
                    }
                    obj = VisualTreeHelper.GetParent(obj);
                }
            }
            catch
            {
                // 命中测试失败时退化为"加到当前选中"
            }
            return _selected;
        }

        private void AddTile(string type, DclTile target)
        {
            if (_current == null)
            {
                MessageBox.Show("请先新建或打开一个 DCL 文件。", "DCL 设计器",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (string.Equals(type, "dialog", StringComparison.OrdinalIgnoreCase))
            {
                AddDialog();
                return;
            }
            // 落在叶子控件上时挂到它的父容器；落在容器上就直接加进容器
            DclTile parent = null;
            if (target != null)
            {
                parent = target.IsContainer ? target : FindParent(target);
            }
            if (parent == null && _selected != null)
            {
                parent = _selected.IsContainer ? _selected : FindParent(_selected);
            }
            if (parent == null)
            {
                parent = _current;
            }
            DclTile tile = DclTileTypes.Create(type, NextKeyIndex(parent));
            parent.Children.Add(tile);
            _selected = tile;
            SyncSource();
            RefreshStructure();
            RenderCanvas();
            RefreshAttributes();
            _status.Text = "已添加 :" + type + " → " + parent.DisplayName;
        }

        /// <summary>给新控件挑一个不冲突的序号（eb1/eb2…），避免 key 撞车。</summary>
        private int NextKeyIndex(DclTile parent)
        {
            int count = 0;
            CountTiles(_current, ref count);
            return count + 1;
        }

        private static void CountTiles(DclTile tile, ref int count)
        {
            if (tile == null)
            {
                return;
            }
            count++;
            for (int i = 0; i < tile.Children.Count; i++)
            {
                CountTiles(tile.Children[i], ref count);
            }
        }

        private void AddDialog()
        {
            string name = "dialog" + (_document.Dialogs.Count + 1);
            DclTile dialog = DclTileTypes.Create("dialog", _document.Dialogs.Count + 1);
            dialog.Name = name;
            _document.Dialogs.Add(dialog);
            _current = dialog;
            _selected = dialog;
            _values = DclRenderer.CollectValues(dialog);
            SyncSource();
            RefreshDialogPicker();
            RefreshStructure();
            RenderCanvas();
            RefreshAttributes();
            _status.Text = "已新增对话框 " + name;
        }

        // ------------------------------------------------------------------
        // 结构树
        // ------------------------------------------------------------------

        private void RefreshStructure()
        {
            _structure.Items.Clear();
            if (_current == null)
            {
                return;
            }
            TreeViewItem root = BuildNode(_current);
            _structure.Items.Add(root);
        }

        private TreeViewItem BuildNode(DclTile tile)
        {
            TreeViewItem node = new TreeViewItem
            {
                Header = tile.DisplayName,
                Tag = tile,
                IsExpanded = true
            };
            for (int i = 0; i < tile.Children.Count; i++)
            {
                node.Items.Add(BuildNode(tile.Children[i]));
            }
            if (ReferenceEquals(tile, _selected))
            {
                node.IsSelected = true;
            }
            return node;
        }

        private void Structure_Selected(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            TreeViewItem item = e.NewValue as TreeViewItem;
            if (item != null && item.Tag is DclTile tile)
            {
                Select(tile);
            }
        }

        private void Select(DclTile tile)
        {
            _selected = tile;
            RenderCanvas();
            RefreshAttributes();
            UpdateSelectionInfo();
            if (tile != null)
            {
                // 源码里跳到对应行，方便对照
                if (tile.Line > 0 && tile.Line <= _source.Document.LineCount)
                {
                    _source.ScrollToLine(tile.Line);
                }
            }
        }

        private void UpdateSelectionInfo()
        {
            if (_selected == null)
            {
                _selectionInfo.Text = "未选中控件（点击画布里的控件选中）";
                return;
            }
            DclTile parent = FindParent(_selected);
            _selectionInfo.Text = _selected.DisplayName
                + (parent != null ? "   ← " + parent.DisplayName : string.Empty);
        }

        /// <summary>自动化：选中第 index 个瓦片（深度优先），返回诊断串（--dclselect 用）。</summary>
        internal string AutomationSelect(int index)
        {
            if (_current == null)
            {
                return "no-dialog";
            }
            var all = new List<DclTile>();
            CollectTiles(_current, all);
            if (all.Count == 0)
            {
                return "no-tile";
            }
            int i = Math.Max(0, Math.Min(index, all.Count - 1));
            Select(all[i]);
            var list = _attributes.ItemsSource as System.Collections.IList;
            return string.Format("selected={0} type={1} attrs={2} rows={3} info=\"{4}\"",
                all[i].DisplayName, all[i].Type, all[i].Attributes.Count,
                list == null ? 0 : list.Count, _selectionInfo.Text);
        }

        private static void CollectTiles(DclTile root, List<DclTile> into)
        {
            foreach (DclTile child in root.Children)
            {
                into.Add(child);
                CollectTiles(child, into);
            }
        }

        private DclTile FindParent(DclTile tile)
        {            if (tile == null || _current == null)
            {
                return null;
            }
            return FindParent(_current, tile);
        }

        private static DclTile FindParent(DclTile root, DclTile target)
        {
            for (int i = 0; i < root.Children.Count; i++)
            {
                if (ReferenceEquals(root.Children[i], target))
                {
                    return root;
                }
                DclTile found = FindParent(root.Children[i], target);
                if (found != null)
                {
                    return found;
                }
            }
            return null;
        }

        // ------------------------------------------------------------------
        // 属性表
        // ------------------------------------------------------------------

        private void RefreshAttributes()
        {
            if (_selected == null)
            {
                _attributes.ItemsSource = null;
                UpdateAttrEmpty("在画布上点一个控件，这里会列出它的 属性 / 值 / 类型；双击值单元格可直接改。");
                return;
            }
            List<DclAttrRow> rows = new List<DclAttrRow>();
            for (int i = 0; i < _selected.Attributes.Count; i++)
            {
                rows.Add(new DclAttrRow(_selected.Attributes[i], OnAttributeChanged));
            }
            _attributes.ItemsSource = rows;
            UpdateAttrEmpty("这个控件还没有属性。点右上角「添加」加一条（常用：key / label / width / value）。");
        }

        private void UpdateAttrEmpty(string text)
        {
            if (_attrEmpty == null)
            {
                return;
            }
            System.Collections.IList list = _attributes.ItemsSource as System.Collections.IList;
            bool empty = list == null || list.Count == 0;
            _attrEmpty.Text = text;
            _attrEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            // 空表时不显示列头，否则提示文字会跟「属性/值/类型」表头叠在一起
            _attributes.HeadersVisibility = empty
                ? DataGridHeadersVisibility.None
                : DataGridHeadersVisibility.Column;
        }

        private void OnAttributeChanged()
        {
            if (_syncing)
            {
                return;
            }
            SyncSource();
            RenderCanvas();
        }

        private void AddAttribute()
        {
            if (_selected == null)
            {
                return;
            }
            PromptDialog nameDialog = new PromptDialog("添加属性", "属性名（英文，如 key / label / width / fixed_width）", "key");
            nameDialog.Owner = this;
            if (nameDialog.ShowDialog() != true || string.IsNullOrWhiteSpace(nameDialog.Value))
            {
                return;
            }
            string name = nameDialog.Value.Trim();
            if (_selected.Has(name))
            {
                _status.Text = "属性已存在：" + name;
                return;
            }
            PromptDialog valueDialog = new PromptDialog("属性值", name + " 的值（留空表示开关属性）", string.Empty);
            valueDialog.Owner = this;
            valueDialog.ShowDialog();
            string value = valueDialog.Value;
            if (string.IsNullOrEmpty(value))
            {
                _selected.SetFlag(name, true);
            }
            else
            {
                int number;
                bool flag;
                bool literal = int.TryParse(value, out number) || bool.TryParse(value, out flag);
                _selected.Set(name, value, !literal);
            }
            SyncSource();
            RefreshAttributes();
            RenderCanvas();
            _status.Text = "已添加属性 " + name;
        }

        private void RemoveAttribute()
        {
            if (_selected == null)
            {
                return;
            }
            DclAttrRow row = _attributes.SelectedItem as DclAttrRow;
            if (row == null)
            {
                _status.Text = "先在属性表里选中一行。";
                return;
            }
            _selected.Attributes.Remove(row.Attribute);
            SyncSource();
            RefreshAttributes();
            RenderCanvas();
        }

        // ------------------------------------------------------------------
        // 画布
        // ------------------------------------------------------------------

        private void RenderCanvas()
        {
            if (_current == null)
            {
                _canvasHost.Child = new TextBlock
                {
                    Text = "没有 dialog 可显示",
                    Margin = new Thickness(30),
                    Foreground = new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99))
                };
                return;
            }
            double scale = 1.0;
            string zoom = _zoomBox.SelectedItem as string;
            double percent;
            if (!string.IsNullOrEmpty(zoom) && double.TryParse(zoom.TrimEnd('%'), out percent))
            {
                scale = percent / 100.0;
            }
            DclRenderOptions options = new DclRenderOptions
            {
                Scale = scale,
                Interactive = false,
                Selected = _selected,
                OnSelect = Select,
                Values = _values
            };
            try
            {
                _canvasHost.Child = DclRenderer.Render(_current, options);
            }
            catch (Exception ex)
            {
                _canvasHost.Child = new TextBlock
                {
                    Text = "渲染失败: " + ex.Message,
                    Margin = new Thickness(20),
                    Foreground = Brushes.Firebrick
                };
            }
            UpdateSelectionInfo();
        }

        // ------------------------------------------------------------------
        // 结构编辑
        // ------------------------------------------------------------------

        private void DeleteSelected()
        {
            if (_selected == null)
            {
                return;
            }
            if (ReferenceEquals(_selected, _current))
            {
                if (_document.Dialogs.Count <= 1)
                {
                    _status.Text = "最后一个 dialog 不能删除。";
                    return;
                }
                _document.Dialogs.Remove(_current);
                _current = _document.Dialogs[0];
                _selected = null;
            }
            else
            {
                DclTile parent = FindParent(_selected);
                if (parent == null)
                {
                    return;
                }
                parent.Children.Remove(_selected);
                _selected = parent;
            }
            SyncSource();
            RefreshDialogPicker();
            RefreshStructure();
            RenderCanvas();
            RefreshAttributes();
        }

        private void MoveSelected(int direction)
        {
            if (_selected == null)
            {
                return;
            }
            DclTile parent = FindParent(_selected);
            if (parent == null)
            {
                return;
            }
            int index = parent.Children.IndexOf(_selected);
            int target = index + direction;
            if (index < 0 || target < 0 || target >= parent.Children.Count)
            {
                return;
            }
            parent.Children.RemoveAt(index);
            parent.Children.Insert(target, _selected);
            SyncSource();
            RefreshStructure();
            RenderCanvas();
        }

        private void WrapSelected(string containerType)
        {
            if (_selected == null || ReferenceEquals(_selected, _current))
            {
                _status.Text = "先选中一个控件再包容器。";
                return;
            }
            DclTile parent = FindParent(_selected);
            if (parent == null)
            {
                return;
            }
            int index = parent.Children.IndexOf(_selected);
            DclTile wrapper = DclTileTypes.Create(containerType, index + 1);
            parent.Children[index] = wrapper;
            wrapper.Children.Add(_selected);
            _selected = wrapper;
            SyncSource();
            RefreshStructure();
            RenderCanvas();
            RefreshAttributes();
            _status.Text = "已用 :" + containerType + " 包住控件";
        }

        private void UnwrapSelected()
        {
            if (_selected == null || ReferenceEquals(_selected, _current))
            {
                _status.Text = "先选中一个控件再移出。";
                return;
            }
            DclTile parent = FindParent(_selected);
            if (parent == null || ReferenceEquals(parent, _current))
            {
                _status.Text = "它已经在最外层了（父级就是对话框）。";
                return;
            }
            DclTile grand = FindParent(parent);
            if (grand == null)
            {
                _status.Text = "找不到更外层容器。";
                return;
            }
            parent.Children.Remove(_selected);
            int index = grand.Children.IndexOf(parent);
            grand.Children.Insert(index < 0 ? grand.Children.Count : index + 1, _selected);
            SyncSource();
            RefreshStructure();
            RenderCanvas();
            RefreshAttributes();
            _status.Text = "已从 " + parent.DisplayName + " 移出到 " + grand.DisplayName;
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (e.Key == Key.Delete && _selected != null && !(_source.IsKeyboardFocusWithin) && !(_attributes.IsKeyboardFocusWithin))
            {
                DeleteSelected();
                e.Handled = true;
            }
            else if (e.Key == Key.S && ctrl)
            {
                SaveDcl(false);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                Select(null);
                e.Handled = true;
            }
        }

        // ------------------------------------------------------------------
        // 文件操作
        // ------------------------------------------------------------------

        private void NewFromTemplate()
        {
            List<PickItem> items = new List<PickItem>();
            IList<DclTemplates.Template> templates = DclTemplates.All();
            for (int i = 0; i < templates.Count; i++)
            {
                items.Add(new PickItem
                {
                    Label = templates[i].Name,
                    Detail = templates[i].Description,
                    Preview = templates[i].Source,
                    Tag = templates[i]
                });
            }
            ListPickerWindow picker = new ListPickerWindow("新建 DCL — 选择模板", "输入以筛选模板", items, true);
            picker.Owner = this;
            if (picker.ShowDialog() == true && picker.Selected != null)
            {
                DclTemplates.Template template = picker.Selected.Tag as DclTemplates.Template;
                if (template != null)
                {
                    _path = null;
                    LoadSource(template.Source, null, false);
                    UpdateTitle();
                }
            }
        }

        private void OpenDcl()
        {
            Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "DCL (*.dcl)|*.dcl|所有文件|*.*"
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }
            try
            {
                LoadSource(File.ReadAllText(dialog.FileName), dialog.FileName, false);
                UpdateTitle();
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开失败: " + ex.Message, "DCL 设计器",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 把当前对话框转成 FDCL / XAML 源码并另存：解析走真实 DclDocument（DesignerModelBridge），
        /// 生成走 DesignerCodeGenerator。原来这套"互转/生成"只能在 DesignerTools 里用自己的正则解析跑，
        /// 遇到嵌套 boxed_column、注释、转义引号就走形；现在统一吃真实解析树。
        /// </summary>
        private void ExportConverted(string target)
        {
            SyncSource();
            string source = _document.ToSource();
            DesignerControlInfo root = DesignerModelBridge.FromDclSource(source);
            if (root == null)
            {
                _status.Text = "转换失败：当前源码解析不出 dialog";
                return;
            }

            string text;
            try
            {
                bool toXaml = string.Equals(target, "xaml", StringComparison.OrdinalIgnoreCase);
                text = toXaml
                    ? DesignerCodeGenerator.Instance.GenerateXaml(root)
                    : DesignerCodeGenerator.Instance.GenerateFdcl(root);
            }
            catch (Exception ex)
            {
                _status.Text = "转换失败：" + ex.Message;
                return;
            }

            bool xaml = string.Equals(target, "xaml", StringComparison.OrdinalIgnoreCase);
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = xaml ? "XAML 文件 (*.xaml)|*.xaml|所有文件|*.*" : "FDCL 文件 (*.fdcl)|*.fdcl|所有文件|*.*",
                FileName = System.IO.Path.GetFileNameWithoutExtension(
                    string.IsNullOrEmpty(_path) ? "dialog" : _path) + (xaml ? ".xaml" : ".fdcl")
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }
            try
            {
                File.WriteAllText(dialog.FileName, text, new UTF8Encoding(false));
                _status.Text = "已导出 " + System.IO.Path.GetFileName(dialog.FileName)
                    + "（" + text.Length.ToString() + " 字符）";
            }
            catch (Exception ex)
            {
                _status.Text = "导出失败：" + ex.Message;
            }
        }

        /// <summary>
        /// 结构检查：把当前画布转成设计器模型后交给 DesignerValidator（原本只有孤立实现）
        /// 跑一遍规则，再顺手用 SpacingDistributionAnalyzer 报一下间距是否均匀。
        /// 结果直接列在对话框里，不另开窗口。
        /// </summary>
        private void CheckStructure()
        {
            SyncSource();
            DesignerControlInfo root = DesignerModelBridge.FromDclSource(_document.ToSource());
            if (root == null)
            {
                _status.Text = "结构检查失败：当前源码解析不出 dialog";
                return;
            }

            var report = new StringBuilder();
            try
            {
                List<DesignValidationResult> results = DesignerValidator.Instance.Validate(root);
                report.AppendLine("控件总数：" + CountControls(root).ToString());
                report.AppendLine("问题数：" + (results == null ? 0 : results.Count).ToString());
                if (results != null && results.Count > 0)
                {
                    int shown = 0;
                    foreach (DesignValidationResult r in results)
                    {
                        if (shown >= 25)
                        {
                            report.AppendLine("…另有 " + (results.Count - shown).ToString() + " 条未列出");
                            break;
                        }
                        report.AppendLine("· [" + (r.Severity ?? "info") + "] " + (r.Rule ?? string.Empty)
                            + (string.IsNullOrEmpty(r.ControlName) ? string.Empty : " (" + r.ControlName + ")")
                            + " " + (r.Message ?? string.Empty));
                        if (!string.IsNullOrEmpty(r.Suggestion))
                        {
                            report.AppendLine("    建议：" + r.Suggestion);
                        }
                        shown++;
                    }
                }

                List<DesignerControlInfo> siblings = root.Children;
                if (siblings.Count >= 2)
                {
                    SpacingAnalysisResult spacing = SpacingDistributionAnalyzer.Instance.Analyze(siblings);
                    report.AppendLine();
                    report.AppendLine("顶层间距：横向平均 " + spacing.AverageHorizontalSpacing.ToString("0.###")
                        + "，纵向平均 " + spacing.AverageVerticalSpacing.ToString("0.###")
                        + "，最大偏差 " + spacing.MaxDeviation.ToString("0.###")
                        + "，均匀=" + spacing.IsUniform
                        + "，建议 " + spacing.RecommendedSpacing.ToString("0.###"));
                    foreach (string issue in spacing.Issues)
                    {
                        report.AppendLine("  - " + issue);
                    }
                }
            }
            catch (Exception ex)
            {
                report.AppendLine("检查过程中出错：" + ex.Message);
            }

            _status.Text = "结构检查完成";
            MessageBox.Show(report.ToString(), "结构检查", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private static int CountControls(DesignerControlInfo node)
        {
            if (node == null)
            {
                return 0;
            }
            int total = 1;
            foreach (DesignerControlInfo child in node.Children)
            {
                total += CountControls(child);
            }
            return total;
        }

        /// <summary>
        /// 保存成功时顺手记一份快照（DesignerVersionHistory，原本只有孤立实现）。
        /// 快照同时存 DCL 与 XAML 两份文本，恢复时只回灌 DCL。
        /// </summary>
        private void CaptureSnapshot()
        {
            try
            {
                string dcl = _document.ToSource();
                DesignerControlInfo root = DesignerModelBridge.FromDclSource(dcl);
                string xaml = root == null ? string.Empty : DesignerCodeGenerator.Instance.GenerateXaml(root);
                string name = System.IO.Path.GetFileName(string.IsNullOrEmpty(_path) ? "未命名" : _path);
                DesignerVersionHistory.Instance.SaveSnapshot(
                    name + "  " + DateTime.Now.ToString("MM-dd HH:mm:ss"), xaml, dcl, "保存时自动快照");
            }
            catch
            {
                // 快照失败不影响保存本身
            }
        }

        /// <summary>历史版本浏览：列表 + 恢复 + 删除，不另开新类型的窗口。</summary>
        private void ShowVersionHistory()
        {
            List<DesignSnapshot> history = DesignerVersionHistory.Instance.GetHistory();
            if (history.Count == 0)
            {
                MessageBox.Show("还没有快照。保存一次就会自动记一份。", "历史版本",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var window = new Window
            {
                Title = "历史版本（共 " + history.Count.ToString() + " 份）",
                Width = 560,
                Height = 420,
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            IdeTheme.Apply(window);

            var list = new ListBox { Margin = new Thickness(8) };
            foreach (DesignSnapshot snapshot in history)
            {
                list.Items.Add(new SnapshotRow(snapshot));
            }
            list.SelectedIndex = 0;

            var restore = new Button { Content = "恢复到画布", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 3, 12, 3) };
            var remove = new Button { Content = "删除选中", Padding = new Thickness(12, 3, 12, 3) };
            var detail = new TextBlock
            {
                Margin = new Thickness(8, 4, 8, 8),
                TextWrapping = TextWrapping.Wrap,
                Text = "选中一条查看详情；恢复会覆盖当前画布（源码里的内容不变，除非你再保存）。"
            };

            list.SelectionChanged += (s, e) =>
            {
                var row = list.SelectedItem as SnapshotRow;
                if (row == null)
                {
                    return;
                }
                detail.Text = row.Snapshot.Name
                    + "\nDCL " + (row.Snapshot.DclContent ?? string.Empty).Length.ToString() + " 字符"
                    + "，XAML " + (row.Snapshot.XamlContent ?? string.Empty).Length.ToString() + " 字符"
                    + (string.IsNullOrEmpty(row.Snapshot.Description) ? string.Empty : "\n" + row.Snapshot.Description);
            };

            restore.Click += (s, e) =>
            {
                var row = list.SelectedItem as SnapshotRow;
                if (row == null || string.IsNullOrEmpty(row.Snapshot.DclContent))
                {
                    return;
                }
                LoadSource(row.Snapshot.DclContent, _path, false);
                _status.Text = "已恢复快照：" + row.Snapshot.Name;
                window.Close();
            };

            remove.Click += (s, e) =>
            {
                var row = list.SelectedItem as SnapshotRow;
                if (row == null)
                {
                    return;
                }
                DesignerVersionHistory.Instance.DeleteSnapshot(row.Snapshot.Id);
                list.Items.Remove(row);
            };

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 8, 8) };
            buttons.Children.Add(restore);
            buttons.Children.Add(remove);

            var rootPanel = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            rootPanel.Children.Add(buttons);
            DockPanel.SetDock(detail, Dock.Bottom);
            rootPanel.Children.Add(detail);
            rootPanel.Children.Add(list);
            window.Content = rootPanel;
            window.ShowDialog();
        }

        private sealed class SnapshotRow
        {
            public SnapshotRow(DesignSnapshot snapshot)
            {
                Snapshot = snapshot;
            }

            public DesignSnapshot Snapshot { get; private set; }

            public override string ToString()
            {
                return Snapshot.Name;
            }
        }

        private void SaveDcl(bool saveAs)
        {
            // 从 .lsp 提取来的：默认写回 lsp 里那几段 (write-line ...)，
            // 以前这里直接 File.WriteAllText(_path, DCL) —— 等于把整个 .lsp 覆盖成 DCL 文本，
            // 一次误点就会毁掉源文件。现在只有"另存为 .dcl"才写独立文件。
            if (!saveAs && IsEmbeddedFromLisp)
            {
                SaveBackToLisp();
                return;
            }

            string path = _path;
            if (saveAs || string.IsNullOrEmpty(path) || DclExtractor.LooksLikeLisp(path))
            {
                Microsoft.Win32.SaveFileDialog dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "DCL (*.dcl)|*.dcl",
                    FileName = string.IsNullOrEmpty(path) || DclExtractor.LooksLikeLisp(path)
                        ? "dialog.dcl"
                        : System.IO.Path.GetFileName(path)
                };
                if (dialog.ShowDialog(this) != true)
                {
                    return;
                }
                path = dialog.FileName;
                // 另存成独立 .dcl 后就不再是"内嵌来源"，后续保存按普通文件走
                _embeddedParts = null;
                _embeddedLispPath = null;
            }
            try
            {
                File.WriteAllText(path, _source.Text, new UTF8Encoding(false));
                _path = path;
                UpdateTitle();
                _status.Text = "已保存 " + path;
                CaptureSnapshot();
            }
            catch (Exception ex)
            {
                MessageBox.Show("保存失败: " + ex.Message, "DCL 设计器",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 把当前 DCL 写回 .lsp 的内嵌段。
        /// 倒着写：先替换最后一段，前面的行号才不会被行数变化带偏。
        /// </summary>
        private void SaveBackToLisp()
        {
            string message;
            bool ok = TryWriteBackToLisp(out message);
            MessageBox.Show(message, "保存到 LISP", MessageBoxButton.OK,
                ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }

        /// <summary>
        /// 把当前 DCL 写回 .lsp 的内嵌段（不弹窗，结果用 message 返回 —— 自动化回归要能直接调）。
        /// 倒着写：先替换最后一段，前面的行号才不会被行数变化带偏。
        /// </summary>
        public bool TryWriteBackToLisp(out string message)
        {
            message = null;
            string lispPath = _embeddedLispPath;
            if (string.IsNullOrEmpty(lispPath) || !File.Exists(lispPath))
            {
                message = "找不到来源文件：" + (lispPath ?? "(空)");
                return false;
            }
            if (_embeddedParts == null || _embeddedParts.Count == 0)
            {
                message = "这份 DCL 不是从 LISP 内嵌段载入的，不能写回。请用「从 LISP 提取…」重新打开。";
                return false;
            }
            List<string> newParts = DclExtractor.SplitCombinedSource(_source.Text, _embeddedParts.Count);
            if (newParts.Count != _embeddedParts.Count)
            {
                message = "当前 DCL 的段数（" + newParts.Count + "）和原来提取的段数（"
                    + _embeddedParts.Count + "）对不上，为避免写错位置，这次没有写回。\n\n"
                    + "如果你增删了 dialog，请先在 IDE 里手工调整 .lsp，再用「另存为 .dcl」导出一份独立文件。";
                return false;
            }

            string current;
            try
            {
                current = File.ReadAllText(lispPath);
            }
            catch (Exception ex)
            {
                message = "读取源文件失败: " + ex.Message;
                return false;
            }

            int replaced = 0;
            var failures = new StringBuilder();
            for (int i = _embeddedParts.Count - 1; i >= 0; i--)
            {
                string next;
                string error;
                if (DclExtractor.WriteBackToLisp(current, _embeddedParts[i], newParts[i], out next, out error))
                {
                    current = next;
                    replaced++;
                }
                else
                {
                    failures.AppendLine("· 第 " + _embeddedParts[i].StartLine + "-" + _embeddedParts[i].EndLine
                        + " 行：" + error);
                }
            }
            if (replaced == 0)
            {
                message = "没有写出任何内容。\n\n" + failures;
                return false;
            }

            try
            {
                // 覆盖前先留一份备份：写回是"改别人的源代码"，必须能回滚
                string backup = lispPath + ".bak_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                File.Copy(lispPath, backup, true);
                File.WriteAllText(lispPath, current, new UTF8Encoding(false));

                // 行号已经变了，重新提取一遍，避免第二次保存写错位置
                _embeddedParts = DclExtractor.FromFile(lispPath);
                _path = lispPath;
                UpdateTitle();
                string summary = "已写回 " + System.IO.Path.GetFileName(lispPath)
                    + "（" + replaced + " 段） · 备份: " + System.IO.Path.GetFileName(backup)
                    + (failures.Length > 0 ? " · 未写回 " + failures.ToString().Trim() : string.Empty);
                _status.Text = summary;

                // IDE 里如果开着这个 lsp，把编辑器内容同步成磁盘最新，否则下次保存会用旧内容覆盖回去
                MainWindow main = Application.Current != null ? Application.Current.MainWindow as MainWindow : null;
                if (main != null)
                {
                    main.ReloadFileFromDisk(lispPath);
                }
                message = summary;
                return true;
            }
            catch (Exception ex)
            {
                message = "写回失败: " + ex.Message;
                return false;
            }
        }

        /// <summary>从 .lsp 里把 (write-line "...") 拼出来的 DCL 抽出来直接可视化。</summary>
        private void ExtractFromLisp()
        {
            Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "AutoLISP (*.lsp;*.lisp;*.mnl)|*.lsp;*.lisp;*.mnl|所有文件|*.*"
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }
            try
            {
                List<EmbeddedDcl> items = DclExtractor.FromFile(dialog.FileName);
                if (items.Count == 0)
                {
                    MessageBox.Show("没有找到 (write-line \"...\") 形式的 DCL。\n\n"
                        + "如果你的 DCL 是用别的方式生成的（例如主控 VLX 内部字符串），请先把生成的 .dcl 存到临时文件再打开。",
                        "从 LISP 提取", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                string combined = DclExtractor.BuildCombinedSource(items);
                LoadSource(combined, dialog.FileName, false);
                // 记住来源：保存时写回这几段 (write-line ...)，而不是覆盖成一个 .dcl
                SetEmbeddedSource(dialog.FileName, items);
                StringBuilder sb = new StringBuilder();
                sb.Append("从 ").Append(System.IO.Path.GetFileName(dialog.FileName))
                  .Append(" 提取 ").Append(items.Count).Append(" 段内嵌 DCL");
                int dynamicLines = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    dynamicLines += items[i].DynamicLines;
                }
                if (dynamicLines > 0)
                {
                    sb.Append("（其中 ").Append(dynamicLines).Append(" 行是 strcat 动态拼接，已用注释标记省略）");
                }
                _status.Text = sb.ToString();
            }
            catch (Exception ex)
            {
                MessageBox.Show("提取失败: " + ex.Message, "从 LISP 提取",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Preview()
        {
            try
            {
                DclPreviewWindow window = new DclPreviewWindow(_document, _path);
                window.Owner = this;
                window.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show("预览失败: " + ex.Message, "DCL 设计器",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SendToIde()
        {
            string fileName = string.IsNullOrEmpty(_path)
                ? (string.IsNullOrEmpty(_current != null ? _current.Name : null) ? "dialog" : _current.Name) + ".dcl"
                : System.IO.Path.GetFileName(_path);
            MainWindow main = Application.Current != null ? Application.Current.MainWindow as MainWindow : null;
            if (main == null)
            {
                Clipboard.SetText(_source.Text);
                _status.Text = "未找到主窗口，已把 DCL 复制到剪贴板。";
                return;
            }
            main.OpenDocumentText(fileName, _source.Text, "DCL");
            _status.Text = "已在主 IDE 中打开 " + fileName;
        }

        private void UpdateTitle()
        {
            string name = string.IsNullOrEmpty(_path) ? "未保存" : System.IO.Path.GetFileName(_path);
            Title = "DCL 设计器 — " + name + "（" + _document.Dialogs.Count + " 个 dialog）";
        }
    }
}
