using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace FreePressIde.Dlx
{
    /// <summary>
    /// UG Block Styler (.dlx) 界面设计器。
    ///
    /// 与 DCL / FDCL 设计器不同，.dlx 的布局不是绝对坐标：
    /// 对话框是"块树"，NX 按块的类型自上而下排；容器（组 / 选项卡 / 滚动窗口）负责分行分列。
    /// 所以这里的画布是"结构预览"——点击选中、拖到容器里改变归属，位置由块顺序决定。
    ///
    /// 编辑的对象始终是原始 XML：属性改了只动那个属性节点，NX 自己写的其它字段一律原样带走，
    /// 保存回去不会把文件改坏。
    /// </summary>
    public sealed class DlxDesignerWindow : Window
    {
        private DlxDocument _doc;
        private DlxBlock _selected;
        private string _filePath;

        private readonly Stack<string> _undo = new Stack<string>();
        private readonly Stack<string> _redo = new Stack<string>();
        private bool _loading;

        private TreeView _tree;
        private StackPanel _canvasBody;
        private Border _canvasDialog;
        private ScrollViewer _canvasScroll;
        private ContentControl _canvasNavHost;
        private StackPanel _propsHost;
        private TextBox _propsFilter;
        private TextBlock _propsTitle;
        private ListBox _toolbox;
        private TextBox _toolboxFilter;
        private ListBox _issues;
        private TextBlock _issuesHint;
        private TextBlock _status;
        private Border _dropHint;

        private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4));
        private static readonly Brush PanelBg = new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7));
        private static readonly Brush BorderGray = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8));
        private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x6A, 0x6A, 0x6A));
        private static readonly Brush DarkText = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E));

        public DlxDesignerWindow() : this(null)
        {
        }

        public DlxDesignerWindow(string path)
        {
            Title = "UG Block Styler 设计器";
            Width = 1420;
            Height = 900;
            MinWidth = 1000;
            MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            // 这是"对话框编辑器"：整窗固定浅色，和 NX 的观感一致；不跟随 IDE 主题，
            // 否则白底对话框夹在深色面板里，控件颜色会两套打架。
            Background = PanelBg;
            BuildUi();
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                LoadFile(path);
            }
            else
            {
                NewDocument("Dialog");
            }
        }

        // ══════════════════════════════ UI ══════════════════════════════

        private void BuildUi()
        {
            Grid outer = new Grid();
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });          // 工具栏
            outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(150) });      // 问题
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });          // 状态

            outer.Children.Add(BuildToolbar());

            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230), MinWidth = 170 });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 320 });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(460), MinWidth = 340 });
            Grid.SetRow(body, 1);
            outer.Children.Add(body);

            Border toolboxHost = BuildToolbox();
            Grid.SetColumn(toolboxHost, 0);
            body.Children.Add(toolboxHost);
            body.Children.Add(GridSplitterAt(1));
            Grid centerHost = BuildCenter();
            Grid.SetColumn(centerHost, 2);
            body.Children.Add(centerHost);
            body.Children.Add(GridSplitterAt(3));
            Border propsHost = BuildPropertyPanel();
            Grid.SetColumn(propsHost, 4);
            body.Children.Add(propsHost);

            Border issuesHost = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0)
            };
            issuesHost.Background = Brushes.White;
            issuesHost.BorderBrush = BorderGray;
            Grid.SetRow(issuesHost, 2);
            issuesHost.Child = BuildIssuePanel();
            outer.Children.Add(issuesHost);

            Border statusBar = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(8, 3, 8, 3)
            };
            statusBar.Background = new SolidColorBrush(Color.FromRgb(0xEC, 0xEC, 0xEC));
            statusBar.BorderBrush = BorderGray;
            _status = new TextBlock { Text = "就绪", FontSize = 12 };
            _status.Foreground = Muted;
            statusBar.Child = _status;
            Grid.SetRow(statusBar, 3);
            outer.Children.Add(statusBar);

            Content = outer;
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (s, e) => Save()));
            InputBindings.Add(new KeyBinding(new RelayCommand(Save), Key.S, ModifierKeys.Control));
        }

        private sealed class RelayCommand : ICommand
        {
            private readonly Action _action;
            public RelayCommand(Action action) { _action = action; }
            public event EventHandler CanExecuteChanged;
            public bool CanExecute(object parameter) { return true; }
            public void Execute(object parameter) { _action(); }
        }

        private static GridSplitter GridSplitterAt(int column)
        {
            GridSplitter splitter = new GridSplitter
            {
                Width = 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = Brushes.Transparent,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                ResizeDirection = GridResizeDirection.Columns
            };
            Grid.SetColumn(splitter, column);
            return splitter;
        }

        private Border BuildToolbar()
        {
            StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 5, 6, 5) };

            bar.Children.Add(ToolButton("新建", "新建一个空对话框", () => NewDocument("Dialog")));
            bar.Children.Add(ToolButton("打开…", "打开已有 .dlx", OpenDialog));
            bar.Children.Add(ToolButton("保存", "保存（Ctrl+S）", Save));
            bar.Children.Add(ToolButton("另存为…", "另存为新的 .dlx", SaveAs));
            bar.Children.Add(Separator());
            bar.Children.Add(ToolButton("撤销", "撤销（Ctrl+Z）", Undo));
            bar.Children.Add(ToolButton("重做", "重做（Ctrl+Y）", Redo));
            bar.Children.Add(Separator());
            bar.Children.Add(ToolButton("上移", "上移一位（Ctrl+↑）", () => MoveSelected(-1)));
            bar.Children.Add(ToolButton("下移", "下移一位（Ctrl+↓）", () => MoveSelected(1)));
            bar.Children.Add(ToolButton("移入组", "移到上一个同级容器里", Indent));
            bar.Children.Add(ToolButton("移出组", "移出当前容器", Outdent));
            bar.Children.Add(Separator());
            bar.Children.Add(ToolButton("复制", "复制（Ctrl+C）", CopySelected));
            bar.Children.Add(ToolButton("粘贴", "粘贴（Ctrl+V）", PasteIntoSelected));
            bar.Children.Add(ToolButton("删除", "删除（Del）", DeleteSelected));
            bar.Children.Add(Separator());
            bar.Children.Add(ToolButton("校验", "检查 API 名、标题、嵌套等问题", ValidateNow));
            bar.Children.Add(ToolButton("预览", "按 NX 的排布预览一遍", ShowPreview));
            bar.Children.Add(ToolButton("生成代码…", "按回调开关生成 C# / C++ 骨架", GenerateCode));

            Border host = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = bar
            };
            host.Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
            host.BorderBrush = BorderGray;
            return host;
        }

        private static FrameworkElement Separator()
        {
            return new Border
            {
                Width = 1,
                Margin = new Thickness(6, 3, 6, 3),
                Background = BorderGray
            };
        }

        private static Button ToolButton(string text, string tip, Action action)
        {
            Button b = new Button
            {
                Content = text,
                Padding = new Thickness(9, 3, 9, 3),
                Margin = new Thickness(0, 0, 4, 0),
                ToolTip = tip,
                FontSize = 12
            };
            b.Click += (s, e) => action();
            return b;
        }

        private Border BuildToolbox()
        {
            Grid panel = new Grid();
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            StackPanel head = new StackPanel { Margin = new Thickness(8, 8, 8, 4) };
            TextBlock title = new TextBlock { Text = "块工具箱", FontWeight = FontWeights.SemiBold };
            
            head.Children.Add(title);
            TextBlock hint = new TextBlock
            {
                Text = "双击加到选中容器；也可拖到画布/树上",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            };
            hint.Foreground = Muted;
            head.Children.Add(hint);
            _toolboxFilter = new TextBox { Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(4, 2, 4, 2) };
            
            _toolboxFilter.TextChanged += (s, e) => RefreshToolbox();
            head.Children.Add(_toolboxFilter);
            panel.Children.Add(head);

            _toolbox = new ListBox
            {
                Margin = new Thickness(6, 0, 6, 6),
                ToolTip = "双击添加",
                Foreground = DarkText
            };
            // IDE 的深色主题在全局里给 ListBoxItem 设了浅色字，这里逐项压回深色
            Style toolboxItemStyle = new Style(typeof(ListBoxItem));
            toolboxItemStyle.Setters.Add(new Setter(Control.ForegroundProperty, DarkText));
            toolboxItemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            _toolbox.ItemContainerStyle = toolboxItemStyle;
            _toolbox.BorderBrush = BorderGray;
            _toolbox.BorderThickness = new Thickness(1);
            _toolbox.MouseDoubleClick += (s, e) => AddFromToolbox();
            _toolbox.PreviewMouseMove += ToolboxMouseMove;
            Grid.SetRow(_toolbox, 1);
            panel.Children.Add(_toolbox);

            Grid.SetRow(panel, 0);
            Border host = new Border
            {
                BorderThickness = new Thickness(0, 0, 1, 0),
                Child = panel
            };
            host.Background = Brushes.White;
            host.BorderBrush = BorderGray;
            return host;
        }

        private sealed class ToolItem
        {
            public DlxBlockTemplate Template;
            public string Label;
            public bool IsHeader;
            public override string ToString() { return Label; }
        }

        private void RefreshToolbox()
        {
            if (_toolbox == null)
            {
                return;
            }
            string filter = (_toolboxFilter != null ? _toolboxFilter.Text : string.Empty) ?? string.Empty;
            filter = filter.Trim();
            _toolbox.Items.Clear();
            foreach (string category in DlxTemplateCatalog.Categories)
            {
                List<DlxBlockTemplate> items = DlxTemplateCatalog.All
                    .Where(t => t.Category == category)
                    .Where(t => filter.Length == 0 ||
                                t.DisplayName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                t.Presentation.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                t.IdPrefix.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    .ToList();
                if (items.Count == 0)
                {
                    continue;
                }
                _toolbox.Items.Add(new ListBoxItem
                {
                    Content = new TextBlock
                    {
                        Text = "— " + category + " —",
                        Foreground = Muted,
                        FontWeight = FontWeights.SemiBold
                    },
                    Tag = new ToolItem { Label = category, IsHeader = true },
                    IsHitTestVisible = false
                });
                foreach (DlxBlockTemplate t in items)
                {
                    ToolItem tool = new ToolItem { Template = t, Label = t.DisplayName + "   (" + t.IdPrefix + ")" };
                    _toolbox.Items.Add(new ListBoxItem
                    {
                        Content = new TextBlock { Text = "   " + tool.Label, Foreground = DarkText },
                        Tag = tool
                    });
                }
            }
        }

        private void ToolboxMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }
            ListBoxItem selected = _toolbox.SelectedItem as ListBoxItem;
            ToolItem item = selected != null ? selected.Tag as ToolItem : null;
            if (item == null || item.IsHeader || item.Template == null)
            {
                return;
            }
            DragDrop.DoDragDrop(_toolbox, new DataObject("dlx-template", item.Template.Class), DragDropEffects.Copy);
        }

        private Grid BuildCenter()
        {
            Grid center = new Grid();
            center.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            center.RowDefinitions.Add(new RowDefinition { Height = new GridLength(190) });

            _canvasDialog = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xBF, 0xBF, 0xBF)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(24),
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 12,
                    ShadowDepth = 2,
                    Opacity = 0.18
                }
            };
            _canvasBody = new StackPanel();
            // 结构：对话框边框 = [内容滚动区][按钮条]。按钮条必须固定在底部，
            // 否则块一多，NX 的"确定/取消"就会被滚出视口 —— 预览看着就像对话框没了按钮。
            Grid frame = new Grid();
            frame.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            frame.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            ScrollViewer bodyScroll = new ScrollViewer
            {
                Content = _canvasBody,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            frame.Children.Add(bodyScroll);

            _canvasNavHost = new ContentControl
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7)),
                BorderBrush = BorderGray,
                BorderThickness = new Thickness(0, 1, 0, 0)
            };
            Grid.SetRow(_canvasNavHost, 1);
            frame.Children.Add(_canvasNavHost);

            _canvasDialog.Child = frame;
            // NX 对话框本身是浅色的，预览区固定按 NX 的观感画，不跟 IDE 深色主题
            TextElement.SetForeground(_canvasDialog, new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)));
            // 外层滚动条交给外层：内层 bodyScroll 已经能滚，两层滚动条只会互相打架。
            _canvasScroll = new ScrollViewer
            {
                Content = _canvasDialog,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                AllowDrop = true
            };
            // 对话框画框高度跟视口走：不这样设，ScrollViewer 会把内容当"无限高"，
            // 星号行退化成内容高度，按钮条依旧被顶到看不见的地方。
            _canvasScroll.SizeChanged += (s, e) =>
            {
                double height = e.NewSize.Height - 48;   // 减去上下各 24 的外边距
                if (_canvasDialog != null && height > 240)
                {
                    _canvasDialog.Height = height;
                }
            };
            _canvasScroll.Background = new SolidColorBrush(Color.FromRgb(0xE9, 0xE9, 0xE9));
            _canvasScroll.DragOver += (s, e) =>
            {
                e.Effects = e.Data.GetDataPresent("dlx-block") || e.Data.GetDataPresent("dlx-template")
                    ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            _canvasScroll.Drop += (s, e) => HandleDropOnCanvas(null, e);
            center.Children.Add(_canvasScroll);

            Grid bottom = new Grid();
            bottom.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            bottom.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            TextBlock caption = new TextBlock
            {
                Text = "结构树（拖到容器可改归属）",
                Margin = new Thickness(10, 6, 10, 4),
                FontSize = 11
            };
            caption.Foreground = Muted;
            bottom.Children.Add(caption);

            _tree = new TreeView
            {
                Margin = new Thickness(6, 0, 6, 6),
                AllowDrop = true
            };
            _tree.BorderBrush = BorderGray;
            _tree.BorderThickness = new Thickness(1);
            _tree.SelectedItemChanged += (s, e) => SelectFromTree();
            _tree.DragOver += (s, e) =>
            {
                e.Effects = e.Data.GetDataPresent("dlx-block") || e.Data.GetDataPresent("dlx-template")
                    ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            _tree.Drop += (s, e) => HandleDropOnCanvas(TreeDropTarget(), e);
            Grid.SetRow(_tree, 1);
            bottom.Children.Add(_tree);
            Grid.SetRow(bottom, 1);
            center.Children.Add(bottom);

            return center;
        }

        private DlxBlock TreeDropTarget()
        {
            TreeViewItem item = _tree.SelectedItem as TreeViewItem;
            if (item == null)
            {
                return null;
            }
            return item.Tag as DlxBlock;
        }

        private Border BuildPropertyPanel()
        {
            Grid panel = new Grid();
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _propsTitle = new TextBlock
            {
                Text = "对话框属性",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(10, 8, 10, 4)
            };
            panel.Children.Add(_propsTitle);
            

            _propsFilter = new TextBox { Padding = new Thickness(4, 2, 4, 2) };
            _propsFilter.TextChanged += (s, e) => { if (!_loading) BuildProperties(); };

            // WPF 的 TextBox 没有 placeholder，这里用一层叠放的灰字提示兜住，
            // 否则属性面板顶上就是一个"空白输入框"，没人知道它是筛选器。
            Grid filterHost = new Grid { Margin = new Thickness(8, 0, 8, 6) };
            filterHost.Children.Add(_propsFilter);
            TextBlock hint = new TextBlock
            {
                Text = "筛选属性…",
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Muted,
                IsHitTestVisible = false
            };
            filterHost.Children.Add(hint);
            _propsFilter.TextChanged += (s, e) =>
            {
                hint.Visibility = string.IsNullOrEmpty(_propsFilter.Text) ? Visibility.Visible : Visibility.Collapsed;
            };
            Grid.SetRow(filterHost, 1);
            panel.Children.Add(filterHost);

            _propsHost = new StackPanel { Margin = new Thickness(6, 0, 6, 6) };
            ScrollViewer scroll = new ScrollViewer
            {
                Content = _propsHost,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            Grid.SetRow(scroll, 2);
            panel.Children.Add(scroll);

            Border propsBorder = new Border
            {
                BorderThickness = new Thickness(1, 0, 0, 0),
                Child = panel
            };
            propsBorder.Background = Brushes.White;
            propsBorder.BorderBrush = BorderGray;
            return propsBorder;
        }

        private Border BuildIssuePanel()
        {
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            StackPanel head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 4, 8, 2) };
            TextBlock caption = new TextBlock { Text = "检查结果", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            
            head.Children.Add(caption);
            Button check = new Button { Content = "重新校验", Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(8, 1, 8, 1) };
            check.Click += (s, e) => ValidateNow();
            head.Children.Add(check);
            g.Children.Add(head);

            _issues = new ListBox { Margin = new Thickness(6, 0, 6, 6) };
            _issues.BorderBrush = BorderGray;
            _issues.BorderThickness = new Thickness(1);
            _issues.MouseDoubleClick += (s, e) => GotoIssue();
            // 0 条问题时面板是整片空白，看着像"没跑校验"。压一层灰字提示（不是 ListBox 项，
            // 免得把"面板条数 == 问题条数"的回归判断搅乱）。
            _issuesHint = new TextBlock
            {
                Text = "✓ 没有发现结构问题（改完块后点「校验」或「重新校验」）",
                Foreground = Muted,
                Margin = new Thickness(16, 10, 8, 0),
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false
            };
            Grid issueStack = new Grid();
            issueStack.Children.Add(_issues);
            issueStack.Children.Add(_issuesHint);
            Grid.SetRow(issueStack, 1);
            g.Children.Add(issueStack);
            Border host = new Border { Child = g };
            host.Background = Brushes.White;
            return host;
        }

        // ══════════════════════════════ 文档生命周期 ══════════════════════════════

        public void NewDocument(string title)
        {
            _doc = DlxDocument.CreateNew(title);
            _filePath = null;
            _selected = null;
            _undo.Clear();
            _redo.Clear();
            RebuildAll();
            SetStatus("新对话框（未保存）。先在右侧改标题，再从左侧工具箱加块。");
        }

        public void LoadFile(string path)
        {
            try
            {
                _doc = DlxDocument.Load(path);
                _filePath = path;
                _selected = null;
                _undo.Clear();
                _redo.Clear();
                RebuildAll();
                SetStatus(path + "  ·  " + _doc.AllBlocks.Count() + " 个块");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "打开 .dlx 失败", MessageBoxButton.OK, MessageBoxImage.Error);
                NewDocument("Dialog");
            }
        }

        private void OpenDialog()
        {
            OpenFileDialog dlg = new OpenFileDialog
            {
                Filter = "NX Block Styler 对话框 (*.dlx)|*.dlx|所有文件 (*.*)|*.*",
                Title = "打开 .dlx"
            };
            if (dlg.ShowDialog(this) == true)
            {
                LoadFile(dlg.FileName);
            }
        }

        private void Save()
        {
            if (string.IsNullOrEmpty(_filePath))
            {
                SaveAs();
                return;
            }
            try
            {
                _doc.Save(_filePath);
                _undo.Clear();
                _redo.Clear();
                SetStatus("已保存：" + _filePath);
                ValidateNow(false);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SaveAs()
        {
            SaveFileDialog dlg = new SaveFileDialog
            {
                Filter = "NX Block Styler 对话框 (*.dlx)|*.dlx",
                FileName = string.IsNullOrEmpty(_filePath) ? "Dialog.dlx" : Path.GetFileName(_filePath),
                Title = "另存为 .dlx"
            };
            if (dlg.ShowDialog(this) != true)
            {
                return;
            }
            try
            {
                _doc.Save(dlg.FileName);
                _filePath = dlg.FileName;
                Title = "UG Block Styler 设计器 — " + Path.GetFileName(_filePath);
                SetStatus("已保存：" + _filePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ══════════════════════════════ 撤销 / 重做 ══════════════════════════════

        private string SelectedId()
        {
            return _selected != null ? _selected.Id : null;
        }

        private void PushUndo()
        {
            if (_loading || _doc == null)
            {
                return;
            }
            _undo.Push(_doc.ToXml());
            if (_undo.Count > 80)
            {
                // 简单截断：栈底的老快照丢掉
                string[] keep = _undo.Take(60).ToArray();
                _undo.Clear();
                for (int i = keep.Length - 1; i >= 0; i--)
                {
                    _undo.Push(keep[i]);
                }
            }
            _redo.Clear();
        }

        private void Undo()
        {
            if (_undo.Count == 0)
            {
                SetStatus("没有可撤销的操作。");
                return;
            }
            _redo.Push(_doc.ToXml());
            _doc = DlxDocument.Parse(_undo.Pop());
            RebuildAllKeepSelection();
        }

        private void Redo()
        {
            if (_redo.Count == 0)
            {
                SetStatus("没有可重做的操作。");
                return;
            }
            _undo.Push(_doc.ToXml());
            _doc = DlxDocument.Parse(_redo.Pop());
            RebuildAllKeepSelection();
        }

        private void RebuildAllKeepSelection()
        {
            string id = SelectedId();
            RebuildAll();
            if (!string.IsNullOrEmpty(id))
            {
                DlxBlock again = _doc.Find(id);
                if (again != null)
                {
                    SelectBlock(again, false);
                }
            }
        }

        // ══════════════════════════════ 渲染 ══════════════════════════════

        private void RebuildAll()
        {
            _loading = true;
            try
            {
                RefreshToolbox();
                BuildTree();
                BuildCanvas();
                BuildProperties();
                UpdateTitle();
            }
            finally
            {
                _loading = false;
            }
            ValidateNow(false);
        }

        private void UpdateTitle()
        {
            string name = string.IsNullOrEmpty(_filePath) ? "未命名" : Path.GetFileName(_filePath);
            Title = "UG Block Styler 设计器 — " + name + (_doc != null && _doc.IsDirty ? " *" : string.Empty);
        }

        private void BuildTree()
        {
            _tree.Items.Clear();
            if (_doc == null)
            {
                return;
            }
            TreeViewItem root = new TreeViewItem
            {
                Header = "对话框  [" + (_doc.Title ?? "") + "]",
                Tag = null,
                IsExpanded = true
            };
            foreach (DlxBlock b in _doc.Blocks)
            {
                root.Items.Add(BuildTreeNode(b));
            }
            _tree.Items.Add(root);
        }

        private TreeViewItem BuildTreeNode(DlxBlock block)
        {
            TextBlock label = new TextBlock();
            label.Inlines.Add(new Run(IconOf(block)) { Foreground = Muted });
            label.Inlines.Add(new Run(" " + (string.IsNullOrEmpty(block.DisplayLabel) ? block.Presentation : block.DisplayLabel)));
            label.Inlines.Add(new Run("  [" + block.ApiName + "]") { Foreground = Muted, FontSize = 11 });

            TreeViewItem node = new TreeViewItem
            {
                Header = label,
                Tag = block,
                IsExpanded = true,
                AllowDrop = true
            };
            foreach (DlxBlock child in block.Children)
            {
                node.Items.Add(BuildTreeNode(child));
            }
            node.DragOver += (s, e) =>
            {
                e.Effects = block.IsContainer && (e.Data.GetDataPresent("dlx-block") || e.Data.GetDataPresent("dlx-template"))
                    ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            node.Drop += (s, e) => HandleDropOnCanvas(block, e);
            return node;
        }

        private static string IconOf(DlxBlock block)
        {
            string cls = block.ClassName ?? string.Empty;
            if (cls.IndexOf("group", StringComparison.OrdinalIgnoreCase) >= 0) return "▣";
            if (cls.IndexOf("tabs", StringComparison.OrdinalIgnoreCase) >= 0) return "▤";
            if (cls.IndexOf("button", StringComparison.OrdinalIgnoreCase) >= 0) return "▭";
            if (cls.IndexOf("toggle", StringComparison.OrdinalIgnoreCase) >= 0) return "☑";
            if (cls.IndexOf("string", StringComparison.OrdinalIgnoreCase) >= 0) return "▭";
            if (cls.IndexOf("selection", StringComparison.OrdinalIgnoreCase) >= 0 ||
                cls.IndexOf("select", StringComparison.OrdinalIgnoreCase) >= 0) return "◎";
            if (cls.IndexOf("label", StringComparison.OrdinalIgnoreCase) >= 0) return "A";
            if (cls.IndexOf("separator", StringComparison.OrdinalIgnoreCase) >= 0) return "—";
            if (cls.IndexOf("tree", StringComparison.OrdinalIgnoreCase) >= 0) return "☰";
            return "•";
        }

        private void BuildCanvas()
        {
            _canvasBody.Children.Clear();
            if (_doc == null)
            {
                return;
            }

            Border titleBar = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2)),
                BorderBrush = BorderGray,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(10, 7, 10, 7)
            };
            Grid titleGrid = new Grid();
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleGrid.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(_doc.Title) ? "（对话框标题为空）" : _doc.Title,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            TextBlock close = new TextBlock { Text = "✕", Foreground = Muted, Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(close, 1);
            titleGrid.Children.Add(close);
            titleBar.Child = titleGrid;
            _canvasBody.Children.Add(titleBar);

            StackPanel rows = new StackPanel { Margin = new Thickness(10) };
            foreach (DlxBlock b in _doc.Blocks)
            {
                rows.Children.Add(BuildCanvasRow(b));
            }
            if (_doc.Blocks.Count == 0)
            {
                rows.Children.Add(new TextBlock
                {
                    Text = "空的对话框：从左边工具箱双击加块，或把块拖进来。",
                    Foreground = Muted,
                    Margin = new Thickness(4, 20, 4, 20)
                });
            }
            _canvasBody.Children.Add(rows);

            if (_canvasNavHost != null)
            {
                _canvasNavHost.Content = BuildNavigationBar();
            }
        }

        private FrameworkElement BuildNavigationBar()
        {
            DlxProperty nav = _doc.DialogProperty("NavigationStyle");
            DlxOption option = nav != null ? nav.SelectedOption : null;
            string style = option != null ? option.Name : "OK Cancel";
            StackPanel bar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(10, 0, 10, 10)
            };
            foreach (string text in NavigationButtons(style))
            {
                bar.Children.Add(new Button
                {
                    Content = text,
                    MinWidth = 74,
                    Margin = new Thickness(6, 0, 0, 0),
                    Padding = new Thickness(8, 3, 8, 3),
                    IsHitTestVisible = false
                });
            }
            return bar;
        }

        private static IEnumerable<string> NavigationButtons(string style)
        {
            if (string.Equals(style, "Close", StringComparison.OrdinalIgnoreCase))
            {
                return new[] { "关闭" };
            }
            if (string.Equals(style, "OK Apply Cancel", StringComparison.OrdinalIgnoreCase))
            {
                return new[] { "确定", "应用", "取消" };
            }
            return new[] { "确定", "取消" };
        }

        /// <summary>画布内的控件一律强制浅色（NX 对话框就是浅色的），避免被 IDE 深色主题染色。</summary>
        private static void Lighten(Control control)
        {
            control.Background = Brushes.White;
            control.Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E));
            control.BorderBrush = new SolidColorBrush(Color.FromRgb(0xB4, 0xB4, 0xB4));
        }

        private FrameworkElement BuildCanvasRow(DlxBlock block)
        {
            if (block.IsContainer)
            {
                // 不用 GroupBox：它的表头会吃 IDE 主题的深色，白底上正好看不见字
                Border box = new Border
                {
                    Margin = new Thickness(0, 3, 0, 6),
                    Padding = new Thickness(8, 4, 8, 6),
                    Tag = block,
                    Background = Brushes.Transparent,
                    BorderBrush = BorderGray,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(2)
                };
                StackPanel stack = new StackPanel();
                TextBlock header = new TextBlock
                {
                    Text = string.IsNullOrEmpty(block.DisplayLabel) ? block.Presentation : block.DisplayLabel,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)),
                    Margin = new Thickness(0, 0, 0, 2)
                };
                stack.Children.Add(header);
                foreach (DlxBlock child in block.Children)
                {
                    stack.Children.Add(BuildCanvasRow(child));
                }
                if (block.Children.Count == 0)
                {
                    stack.Children.Add(new TextBlock
                    {
                        Text = "（空容器）",
                        Foreground = Muted,
                        FontStyle = FontStyles.Italic,
                        Margin = new Thickness(2, 6, 2, 6)
                    });
                }
                box.Child = stack;
                if (!block.IsVisible)
                {
                    box.Opacity = 0.45;
                }
                AttachRowEvents(box, block, true);
                return box;
            }

            Grid row = new Grid { Margin = new Thickness(0, 2, 0, 2), MinHeight = 26, Tag = block };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            string labelText = block.DisplayLabel;
            TextBlock label = new TextBlock
            {
                Text = string.IsNullOrEmpty(labelText) ? block.Presentation : labelText,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = block.IsEnabled ? Brushes.Black : Muted
            };
            row.Children.Add(label);

            FrameworkElement editor = BuildEditorPreview(block);
            Grid.SetColumn(editor, 1);
            row.Children.Add(editor);

            if (!block.IsVisible)
            {
                row.Opacity = 0.45;
            }
            AttachRowEvents(row, block, false);
            return row;
        }

        /// <summary>画布上的"控件长什么样"：只求一眼能认出类型，不追求像素级还原 NX。</summary>
        private FrameworkElement BuildEditorPreview(DlxBlock block)
        {
            string cls = block.ClassName ?? string.Empty;
            string type = DlxCodeGen.TypeOf(block);
            Brush disabled = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2));

            if (cls.IndexOf("separator", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new Border { Height = 1, Background = BorderGray, VerticalAlignment = VerticalAlignment.Center };
            }
            if (cls.IndexOf("toggle", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new CheckBox { Content = block.DisplayLabel, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            }
            if (cls.IndexOf("button", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new Button
                {
                    Content = string.IsNullOrEmpty(block.DisplayLabel) ? "按钮" : block.DisplayLabel,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    MinWidth = 90,
                    Padding = new Thickness(8, 2, 8, 2),
                    IsHitTestVisible = false
                };
            }
            if (cls.IndexOf("label", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new TextBlock
                {
                    Text = string.IsNullOrEmpty(block.DisplayLabel) ? "标签" : block.DisplayLabel,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                };
            }
            if (cls.IndexOf("enum", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ComboBox combo = new ComboBox { IsHitTestVisible = false, MinWidth = 160, HorizontalAlignment = HorizontalAlignment.Left };
                Lighten(combo);
                Style previewItemStyle = new Style(typeof(ComboBoxItem));
                previewItemStyle.Setters.Add(new Setter(Control.ForegroundProperty, DarkText));
                combo.ItemContainerStyle = previewItemStyle;
                DlxProperty valueProp = block.Properties.FirstOrDefault(p => p.IsEnum);
                if (valueProp != null)
                {
                    foreach (DlxOption o in valueProp.Options)
                    {
                        combo.Items.Add(o.Name);
                    }
                    if (valueProp.SelectedOption != null)
                    {
                        combo.SelectedItem = valueProp.SelectedOption.Name;
                    }
                }
                return combo;
            }
            if (cls.IndexOf("list_box", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ListBox list = new ListBox { Height = 68, IsHitTestVisible = false };
                Lighten(list);
                list.Items.Add("（运行期填充）");
                return list;
            }
            if (cls.IndexOf("tree", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new Border
                {
                    Height = 84,
                    Background = disabled,
                    BorderBrush = BorderGray,
                    BorderThickness = new Thickness(1),
                    Child = new TextBlock { Text = "树 / 表格", Foreground = Muted, Margin = new Thickness(6), FontSize = 11 }
                };
            }
            if (cls.IndexOf("table", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new Border
                {
                    Height = 72,
                    Background = disabled,
                    BorderBrush = BorderGray,
                    BorderThickness = new Thickness(1),
                    Child = new TextBlock { Text = "表格", Foreground = Muted, Margin = new Thickness(6), FontSize = 11 }
                };
            }
            if (cls.IndexOf("color", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(new Border
                {
                    Width = 34,
                    Height = 18,
                    Background = new SolidColorBrush(Color.FromRgb(0x2E, 0x74, 0xB5)),
                    BorderBrush = BorderGray,
                    BorderThickness = new Thickness(1)
                });
                sp.Children.Add(new TextBlock { Text = " 颜色", VerticalAlignment = VerticalAlignment.Center, Foreground = Muted, FontSize = 11 });
                return sp;
            }
            if (cls.IndexOf("File", StringComparison.OrdinalIgnoreCase) >= 0 ||
                cls.IndexOf("Folder", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                TextBox tb = new TextBox { IsReadOnly = true, Text = "（未选择）" };
                Lighten(tb);
                g.Children.Add(tb);
                Button browse = new Button { Content = "…", Width = 28, Margin = new Thickness(4, 0, 0, 0), IsHitTestVisible = false };
                Lighten(browse);
                Grid.SetColumn(browse, 1);
                g.Children.Add(browse);
                return g;
            }
            if (cls.IndexOf("selection", StringComparison.OrdinalIgnoreCase) >= 0 ||
                cls.IndexOf("select", StringComparison.OrdinalIgnoreCase) >= 0 ||
                cls.IndexOf("_select", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new Border
                {
                    Height = 28,
                    Background = disabled,
                    BorderBrush = BorderGray,
                    BorderThickness = new Thickness(1),
                    Child = new TextBlock
                    {
                        Text = "选择对象（" + type + "）",
                        Foreground = Muted,
                        Margin = new Thickness(6, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        FontSize = 11
                    }
                };
            }
            if (cls.IndexOf("multiline", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                TextBox tb = new TextBox { Height = 52, IsReadOnly = true, AcceptsReturn = true, Text = "（多行文本）" };
                Lighten(tb);
                tb.Foreground = Muted;
                return tb;
            }
            if (cls.IndexOf("drawing", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new Border
                {
                    Height = 80,
                    Background = new SolidColorBrush(Color.FromRgb(0xFA, 0xFA, 0xFA)),
                    BorderBrush = BorderGray,
                    BorderThickness = new Thickness(1),
                    Child = new TextBlock { Text = "绘图区", Foreground = Muted, Margin = new Thickness(6), FontSize = 11 }
                };
            }

            // 输入类兜底：文本框
            string hint = type;
            DlxProperty cue = block.Property("Cue");
            if (cue != null && !string.IsNullOrEmpty(cue.RawValue))
            {
                hint = cue.RawValue;
            }
            TextBox plain = new TextBox
            {
                Text = "（" + hint + "）",
                IsReadOnly = true,
                MinWidth = 140
            };
            Lighten(plain);
            plain.Foreground = Muted;
            return plain;
        }

        private void AttachRowEvents(FrameworkElement element, DlxBlock block, bool isContainer)
        {
            element.MouseLeftButtonDown += (s, e) =>
            {
                SelectBlock(block, true);
                e.Handled = true;
            };
            if (isContainer)
            {
                element.AllowDrop = true;
                element.DragOver += (s, e) =>
                {
                    e.Effects = e.Data.GetDataPresent("dlx-block") || e.Data.GetDataPresent("dlx-template")
                        ? DragDropEffects.Move : DragDropEffects.None;
                    e.Handled = true;
                };
                element.Drop += (s, e) => HandleDropOnCanvas(block, e);
            }
            if (ReferenceEquals(block.Item, _selected != null ? _selected.Item : null))
            {
                element.Effect = null;
                if (element is Border border)
                {
                    border.BorderBrush = Accent;
                    border.BorderThickness = new Thickness(border.BorderThickness.Left == 0 ? 0 : 1);
                }
            }
        }

        // ══════════════════════════════ 选择 / 属性 ══════════════════════════════

        private void SelectFromTree()
        {
            if (_loading)
            {
                return;
            }
            TreeViewItem item = _tree.SelectedItem as TreeViewItem;
            DlxBlock block = item != null ? item.Tag as DlxBlock : null;
            SelectBlock(block, false);
        }

        private void SelectBlock(DlxBlock block, bool repaint)
        {
            _selected = block;
            if (repaint)
            {
                BuildCanvas();
            }
            BuildProperties();
            UpdateTitle();
        }

        private void BuildProperties()
        {
            _propsHost.Children.Clear();
            if (_doc == null)
            {
                return;
            }
            string filter = (_propsFilter != null ? _propsFilter.Text : string.Empty) ?? string.Empty;
            filter = filter.Trim();

            if (_selected == null)
            {
                _propsTitle.Text = "对话框属性";
                _propsHost.Children.Add(SectionTitle("对话框"));
                AddPropertyRows(_doc.DialogProperties, filter);
                _propsHost.Children.Add(SectionTitle("代码生成（AutoGenData）"));
                AddPropertyRows(_doc.AutoGenProperties, filter);
                _propsHost.Children.Add(new TextBlock
                {
                    Text = "选中画布/树里的块可编辑该块的属性。",
                    Foreground = Muted,
                    Margin = new Thickness(6, 10, 6, 6),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 11
                });
                return;
            }

            DlxBlock block = _selected;
            _propsTitle.Text = "块属性：" + (string.IsNullOrEmpty(block.DisplayLabel) ? block.Presentation : block.DisplayLabel);

            // ID / API Name
            Grid idRow = new Grid { Margin = new Thickness(6, 4, 6, 8) };
            idRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
            idRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            idRow.Children.Add(new TextBlock { Text = "API Name", VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
            TextBox idBox = new TextBox { Text = block.ApiName, Padding = new Thickness(3, 1, 3, 1) };
            idBox.LostFocus += (s, e) => RenameBlock(block, idBox.Text);
            idBox.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    RenameBlock(block, idBox.Text);
                    e.Handled = true;
                }
            };
            Grid.SetColumn(idBox, 1);
            idRow.Children.Add(idBox);
            _propsHost.Children.Add(idRow);

            _propsHost.Children.Add(new TextBlock
            {
                Text = "类型：" + block.Presentation + "    " + block.ClassName,
                Foreground = Muted,
                FontSize = 11,
                Margin = new Thickness(6, 0, 6, 6),
                TextWrapping = TextWrapping.Wrap
            });

            List<DlxProperty> props = block.Properties.Where(p => !p.IsContainerSlot).ToList();
            IEnumerable<IGrouping<string, DlxProperty>> groups = props
                .GroupBy(p => GroupLabel(p.Group))
                .OrderBy(g => GroupOrder(g.Key));
            foreach (IGrouping<string, DlxProperty> group in groups)
            {
                Expander exp = new Expander
                {
                    Header = group.Key,
                    IsExpanded = group.Key != "其它",
                    Margin = new Thickness(2, 2, 2, 2)
                };
                StackPanel content = new StackPanel { Margin = new Thickness(4, 4, 2, 4) };
                AddPropertyRows(group.ToList(), filter, content);
                exp.Content = content;
                _propsHost.Children.Add(exp);
            }

            if (block.IsContainer)
            {
                _propsHost.Children.Add(new TextBlock
                {
                    Text = "子控件（" + block.Children.Count + "）：在画布或树上拖放来增删/排序。",
                    Foreground = Muted,
                    FontSize = 11,
                    Margin = new Thickness(6, 8, 6, 6),
                    TextWrapping = TextWrapping.Wrap
                });
            }
        }

        private void AddPropertyRows(IEnumerable<DlxProperty> properties, string filter)
        {
            AddPropertyRows(properties, filter, _propsHost);
        }

        private void AddPropertyRows(IEnumerable<DlxProperty> properties, string filter, Panel host)
        {
            foreach (DlxProperty p in properties)
            {
                string caption = PropertyLabel(p);
                if (filter.Length > 0 &&
                    caption.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 &&
                    p.Id.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                Grid row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(122) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                TextBlock label = new TextBlock
                {
                    Text = caption,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = p.Id + "  (" + p.Type + ")"
                };
                row.Children.Add(label);

                FrameworkElement editor = BuildPropertyEditor(p);
                Grid.SetColumn(editor, 1);
                row.Children.Add(editor);
                host.Children.Add(row);
            }
        }

        private FrameworkElement BuildPropertyEditor(DlxProperty p)
        {
            if (p.IsLogical)
            {
                CheckBox box = new CheckBox
                {
                    IsChecked = p.BoolValue,
                    VerticalAlignment = VerticalAlignment.Center
                };
                box.Checked += (s, e) => SetProperty(p, () => p.BoolValue = true, true);
                box.Unchecked += (s, e) => SetProperty(p, () => p.BoolValue = false, true);
                return box;
            }
            if (p.IsEnum)
            {
                ComboBox combo = new ComboBox { Padding = new Thickness(2, 0, 2, 0), Foreground = DarkText };
                Style comboItemStyle = new Style(typeof(ComboBoxItem));
                comboItemStyle.Setters.Add(new Setter(Control.ForegroundProperty, DarkText));
                comboItemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.White));
                combo.ItemContainerStyle = comboItemStyle;
                List<DlxOption> options = p.Options;
                foreach (DlxOption o in options)
                {
                    // 只放显示名：DlxOption 每次读取都是新实例，按对象塞进去会匹配不上、显示空白
                    combo.Items.Add(o.Name);
                }
                DlxOption current = p.SelectedOption;
                if (current != null)
                {
                    int index = options.FindIndex(o => o.Value == current.Value);
                    if (index >= 0)
                    {
                        combo.SelectedIndex = index;
                    }
                }
                combo.SelectionChanged += (s, e) =>
                {
                    int index = combo.SelectedIndex;
                    if (index >= 0 && index < options.Count)
                    {
                        DlxOption chosen = options[index];
                        SetProperty(p, () => p.SelectOption(chosen), true);
                    }
                };
                return combo;
            }
            if (p.IsInteger)
            {
                TextBox tb = new TextBox { Text = p.RawValue };
                CommitOnLostFocus(tb, () =>
                {
                    int v;
                    if (int.TryParse(tb.Text.Trim(), out v))
                    {
                        SetProperty(p, () => p.IntValue = v, true);
                    }
                    else
                    {
                        tb.Text = p.RawValue;
                    }
                });
                return tb;
            }
            if (p.IsDouble)
            {
                TextBox tb = new TextBox { Text = p.RawValue };
                CommitOnLostFocus(tb, () =>
                {
                    double v;
                    if (double.TryParse(tb.Text.Trim(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out v))
                    {
                        SetProperty(p, () => p.DoubleValue = v, true);
                    }
                    else
                    {
                        tb.Text = p.RawValue;
                    }
                });
                return tb;
            }
            if (p.IsText && (p.RawValue ?? string.Empty).Length > 60)
            {
                TextBox tb = new TextBox { Text = p.RawValue, AcceptsReturn = true, Height = 56, TextWrapping = TextWrapping.Wrap };
                CommitOnLostFocus(tb, () => SetProperty(p, () => p.RawValue = tb.Text, true));
                return tb;
            }
            TextBox plain = new TextBox { Text = p.RawValue };
            CommitOnLostFocus(plain, () => SetProperty(p, () => p.RawValue = plain.Text, true));
            return plain;
        }

        private static void CommitOnLostFocus(TextBox box, Action commit)
        {
            box.LostFocus += (s, e) => commit();
            box.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    commit();
                    e.Handled = true;
                }
            };
        }

        /// <summary>改属性：记撤销、重画。</summary>
        private void SetProperty(DlxProperty p, Action apply, bool repaint)
        {
            if (_loading || p == null)
            {
                return;
            }
            PushUndo();
            apply();
            _loading = true;
            try
            {
                if (repaint)
                {
                    BuildCanvas();
                    BuildTree();
                    SelectBlock(_doc.Find(SelectedId()) ?? _selected, false);
                }
            }
            finally
            {
                _loading = false;
            }
            UpdateTitle();
            ValidateNow(false);
        }

        // ══════════════════════════════ 块操作 ══════════════════════════════

        private DlxBlock TargetContainer()
        {
            if (_selected == null)
            {
                return null;   // 顶层
            }
            if (_selected.IsContainer)
            {
                return _selected;
            }
            return _selected.Parent;
        }

        private void AddFromToolbox()
        {
            ListBoxItem selected = _toolbox.SelectedItem as ListBoxItem;
            ToolItem item = selected != null ? selected.Tag as ToolItem : null;
            if (item == null || item.IsHeader || item.Template == null)
            {
                return;
            }
            AddBlock(item.Template, TargetContainer());
        }

        private void AddBlock(DlxBlockTemplate template, DlxBlock container, int index = -1)
        {
            PushUndo();
            DlxBlock block = DlxTemplateCatalog.Instantiate(_doc, template, container);
            if (block == null)
            {
                return;
            }
            if (container == null)
            {
                _doc.AppendTopLevel(block, index);
            }
            else
            {
                container.AppendChild(block, index);
            }
            _selected = block;
            RebuildAll();
            SelectBlock(block, true);
            SetStatus("已添加：" + template.DisplayName + "  [" + block.ApiName + "]");
        }

        private void HandleDropOnCanvas(DlxBlock container, DragEventArgs e)
        {
            if (_doc == null)
            {
                return;
            }
            string templateClass = e.Data.GetData("dlx-template") as string;
            string blockId = e.Data.GetData("dlx-block") as string;
            try
            {
                if (!string.IsNullOrEmpty(templateClass))
                {
                    DlxBlockTemplate t = DlxTemplateCatalog.Find(templateClass);
                    if (t != null)
                    {
                        AddBlock(t, container);
                    }
                }
                else if (!string.IsNullOrEmpty(blockId))
                {
                    DlxBlock moving = _doc.Find(blockId);
                    if (moving != null)
                    {
                        MoveBlock(moving, container);
                    }
                }
            }
            finally
            {
                e.Handled = true;
            }
        }

        private void MoveBlock(DlxBlock block, DlxBlock target)
        {
            if (block == null)
            {
                return;
            }
            if (target != null && (ReferenceEquals(target.Item, block.Item) || IsAncestor(block, target)))
            {
                SetStatus("不能把块移进它自己的子容器。");
                return;
            }
            if (target != null && !target.IsContainer)
            {
                target = target.Parent;
            }
            PushUndo();
            int index = block.IndexInParent();
            DlxBlock oldParent = block.Parent;
            block.Detach();
            if (target == null)
            {
                _doc.AppendTopLevel(block, -1);
            }
            else
            {
                target.AppendChild(block, -1);
            }
            RebuildAll();
            DlxBlock again = _doc.Find(block.Id);
            SelectBlock(again, true);
            SetStatus("已移动 [" + block.ApiName + "] → " + (target == null ? "对话框顶层" : target.ApiName));
        }

        private static bool IsAncestor(DlxBlock candidate, DlxBlock node)
        {
            for (DlxBlock p = node; p != null; p = p.Parent)
            {
                if (ReferenceEquals(p.Item, candidate.Item))
                {
                    return true;
                }
            }
            return false;
        }

        private void DeleteSelected()
        {
            if (_selected == null)
            {
                return;
            }
            string id = _selected.ApiName;
            PushUndo();
            _selected.Detach();
            _selected = null;
            RebuildAll();
            SetStatus("已删除 [" + id + "]（可撤销）");
        }

        private string _clipboard;

        private void CopySelected()
        {
            if (_selected == null)
            {
                return;
            }
            _clipboard = _selected.Item.ToString(System.Xml.Linq.SaveOptions.DisableFormatting);
            SetStatus("已复制 [" + _selected.ApiName + "]");
        }

        private void PasteIntoSelected()
        {
            if (string.IsNullOrEmpty(_clipboard))
            {
                SetStatus("剪贴板是空的。");
                return;
            }
            try
            {
                System.Xml.Linq.XElement element = System.Xml.Linq.XElement.Parse(_clipboard);
                DlxBlock clone = new DlxBlock(element, _doc);
                PushUndo();
                string id = _doc.NewId(PrefixOf(clone));
                Renumber(clone, id);
                DlxBlock container = TargetContainer();
                if (container == null)
                {
                    _doc.AppendTopLevel(clone, -1);
                }
                else
                {
                    container.AppendChild(clone, -1);
                }
                RebuildAll();
                SelectBlock(_doc.Find(id), true);
                SetStatus("已粘贴为 [" + id + "]");
            }
            catch (Exception ex)
            {
                SetStatus("粘贴失败：" + ex.Message);
            }
        }

        private void Renumber(DlxBlock root, string newId)
        {
            root.Id = newId;
            root.ApiName = newId;
            // 子块重排，避免和现有块撞名
            foreach (DlxBlock child in root.Children)
            {
                string childId = _doc.NewId(DlxTemplatesPrefix(child));
                Renumber(child, childId);
            }
        }

        private static string PrefixOf(DlxBlock block)
        {
            DlxBlockTemplate t = DlxTemplateCatalog.Find(block.ClassName);
            return t != null ? t.IdPrefix : "block";
        }

        private static string DlxTemplatesPrefix(DlxBlock block)
        {
            return PrefixOf(block);
        }

        private void MoveSelected(int delta)
        {
            if (_selected == null)
            {
                return;
            }
            DlxBlock parent = _selected.Parent;
            List<DlxBlock> siblings = parent == null ? _doc.Blocks : parent.Children;
            int index = siblings.FindIndex(b => ReferenceEquals(b.Item, _selected.Item));
            int target = index + delta;
            if (index < 0 || target < 0 || target >= siblings.Count)
            {
                return;
            }
            PushUndo();
            _selected.Detach();
            if (parent == null)
            {
                _doc.AppendTopLevel(_selected, target);
            }
            else
            {
                parent.AppendChild(_selected, target);
            }
            RebuildAll();
            SelectBlock(_doc.Find(_selected.Id), true);
        }

        private void Indent()
        {
            if (_selected == null)
            {
                return;
            }
            DlxBlock parent = _selected.Parent;
            List<DlxBlock> siblings = parent == null ? _doc.Blocks : parent.Children;
            int index = siblings.FindIndex(b => ReferenceEquals(b.Item, _selected.Item));
            if (index <= 0)
            {
                SetStatus("上方没有同级块，无法移入。");
                return;
            }
            DlxBlock previous = siblings[index - 1];
            if (!previous.IsContainer)
            {
                SetStatus("上一个同级块「" + previous.DisplayLabel + "」不是容器，无法移入。");
                return;
            }
            PushUndo();
            _selected.Detach();
            previous.AppendChild(_selected, -1);
            RebuildAll();
            SelectBlock(_doc.Find(_selected.Id), true);
            SetStatus("已移入 [" + previous.ApiName + "]");
        }

        private void Outdent()
        {
            if (_selected == null)
            {
                return;
            }
            DlxBlock parent = _selected.Parent;
            if (parent == null)
            {
                SetStatus("已经在顶层。");
                return;
            }
            DlxBlock grand = parent.Parent;
            List<DlxBlock> siblings = grand == null ? _doc.Blocks : grand.Children;
            int parentIndex = siblings.FindIndex(b => ReferenceEquals(b.Item, parent.Item));
            PushUndo();
            _selected.Detach();
            if (grand == null)
            {
                _doc.AppendTopLevel(_selected, parentIndex + 1);
            }
            else
            {
                grand.AppendChild(_selected, parentIndex + 1);
            }
            RebuildAll();
            SelectBlock(_doc.Find(_selected.Id), true);
            SetStatus("已移出 [" + parent.ApiName + "]");
        }

        private void RenameBlock(DlxBlock block, string newName)
        {
            if (block == null)
            {
                return;
            }
            newName = (newName ?? string.Empty).Trim();
            if (newName == block.ApiName)
            {
                return;
            }
            if (!System.Text.RegularExpressions.Regex.IsMatch(newName, @"^[A-Za-z_][A-Za-z0-9_]*$"))
            {
                MessageBox.Show(this, "API Name 只能使用字母、数字、下划线，且不能以数字开头。", "改名", MessageBoxButton.OK, MessageBoxImage.Warning);
                BuildProperties();
                return;
            }
            DlxBlock exists = _doc.Find(newName);
            if (exists != null && !ReferenceEquals(exists.Item, block.Item))
            {
                MessageBox.Show(this, "已经有同名块：" + newName, "改名", MessageBoxButton.OK, MessageBoxImage.Warning);
                BuildProperties();
                return;
            }
            PushUndo();
            string oldId = block.Id;
            // 容器槽里的 id 必须跟着改，否则 NX 会丢这个控件
            System.Xml.Linq.XElement slot = block.Item.Parent;
            if (slot != null && slot.Name.LocalName == "Property")
            {
                slot.SetAttributeValue("id", newName);
                slot.SetAttributeValue("name", newName);
            }
            block.Id = newName;
            block.ApiName = newName;
            RebuildAll();
            SelectBlock(_doc.Find(newName), true);
            SetStatus("[" + oldId + "] 改名为 [" + newName + "]");
        }

        // ══════════════════════════════ 校验 / 预览 / 代码 ══════════════════════════════

        private void ValidateNow()
        {
            ValidateNow(true);
        }

        private void ValidateNow(bool announce)
        {
            if (_doc == null)
            {
                return;
            }
            List<DlxIssue> issues = DlxValidator.Validate(_doc);
            _issues.Items.Clear();
            foreach (DlxIssue issue in issues)
            {
                _issues.Items.Add(issue);
            }
            if (_issuesHint != null)
            {
                _issuesHint.Visibility = issues.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            int errors = issues.Count(i => i.Level == DlxIssueLevel.Error);
            int warnings = issues.Count(i => i.Level == DlxIssueLevel.Warning);
            if (announce)
            {
                SetStatus(errors + " 个错误 / " + warnings + " 个警告 / " + (issues.Count - errors - warnings) + " 条提示");
            }
            else if (errors > 0)
            {
                SetStatus("校验：" + errors + " 个错误，保存前请先看下面的检查结果。");
            }
        }

        private void GotoIssue()
        {
            DlxIssue issue = _issues.SelectedItem as DlxIssue;
            if (issue == null || string.IsNullOrEmpty(issue.BlockId))
            {
                return;
            }
            DlxBlock block = _doc.Find(issue.BlockId);
            if (block != null)
            {
                SelectBlock(block, true);
                SetStatus(issue.ToString());
            }
        }

        private void ShowPreview()
        {
            if (_doc == null)
            {
                return;
            }
            Window preview = new Window
            {
                Title = "预览 — " + (_doc.Title ?? "Dialog"),
                Width = 620,
                Height = 720,
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.FromRgb(0xE9, 0xE9, 0xE9))
            };
            StackPanel body = new StackPanel();
            Border dialog = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xBF, 0xBF, 0xBF)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(20),
                Child = body
            };
            Border titleBar = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2)),
                BorderBrush = BorderGray,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(10, 7, 10, 7),
                Child = new TextBlock { Text = _doc.Title ?? string.Empty, FontWeight = FontWeights.SemiBold }
            };
            body.Children.Add(titleBar);
            StackPanel rows = new StackPanel { Margin = new Thickness(10) };
            foreach (DlxBlock b in _doc.Blocks)
            {
                rows.Children.Add(BuildCanvasRow(b));
            }
            body.Children.Add(rows);
            body.Children.Add(BuildNavigationBar());
            preview.Content = new ScrollViewer { Content = dialog, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            preview.ShowDialog();
        }

        private void GenerateCode()
        {
            if (_doc == null)
            {
                return;
            }
            List<DlxIssue> issues = DlxValidator.Validate(_doc);
            if (issues.Any(i => i.Level == DlxIssueLevel.Error))
            {
                MessageBox.Show(this,
                    "还有 " + issues.Count(i => i.Level == DlxIssueLevel.Error) + " 个错误，先在下面「检查结果」里处理（双击可定位）。",
                    "生成代码", MessageBoxButton.OK, MessageBoxImage.Warning);
                ValidateNow();
                return;
            }

            string csharp = DlxCodeGen.GenerateCSharp(_doc);
            string cpp = DlxCodeGen.GenerateCpp(_doc);

            Window win = new Window
            {
                Title = "生成代码 — " + (_doc.Title ?? "Dialog"),
                Width = 980,
                Height = 720,
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TabControl tabs = new TabControl();
            TextBox csBox = new TextBox { Text = csharp, FontFamily = new FontFamily("Consolas"), AcceptsReturn = true, IsReadOnly = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.NoWrap };
            TextBox cppBox = new TextBox { Text = cpp, FontFamily = new FontFamily("Consolas"), AcceptsReturn = true, IsReadOnly = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.NoWrap };
            tabs.Items.Add(new TabItem { Header = "C#", Content = csBox });
            tabs.Items.Add(new TabItem { Header = "C++", Content = cppBox });
            if (DlxCodeGen.PrefersCpp(_doc))
            {
                tabs.SelectedIndex = 1;
            }
            g.Children.Add(tabs);

            StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8) };
            Button saveCs = new Button { Content = "保存 C#…", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 6, 0) };
            saveCs.Click += (s, e) => SaveCode(csBox.Text, ".cs", "C# 文件 (*.cs)|*.cs");
            Button saveCpp = new Button { Content = "保存 C++…", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 6, 0) };
            saveCpp.Click += (s, e) => SaveCode(cppBox.Text, ".cpp", "C++ 文件 (*.cpp)|*.cpp");
            Button close = new Button { Content = "关闭", Padding = new Thickness(12, 4, 12, 4), IsCancel = true };
            bar.Children.Add(saveCs);
            bar.Children.Add(saveCpp);
            bar.Children.Add(close);
            Grid.SetRow(bar, 1);
            g.Children.Add(bar);
            close.Click += (s, e) => win.Close();

            win.Content = g;
            win.ShowDialog();
        }

        private void SaveCode(string text, string ext, string filter)
        {
            SaveFileDialog dlg = new SaveFileDialog
            {
                Filter = filter,
                FileName = Path.GetFileNameWithoutExtension(_filePath ?? "Dialog") + ext,
                InitialDirectory = string.IsNullOrEmpty(_filePath) ? null : Path.GetDirectoryName(_filePath)
            };
            if (dlg.ShowDialog(this) != true)
            {
                return;
            }
            try
            {
                File.WriteAllText(dlg.FileName, text, new UTF8Encoding(false));
                SetStatus("已保存：" + dlg.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ══════════════════════════════ 属性/分组显示名 ══════════════════════════════

        private static readonly Dictionary<string, string> PropertyNames =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "API Name", "API 名" },
                { "Title", "标题" },
                { "Label", "标签文字" },
                { "Cue", "提示文字" },
                { "ToolTip", "气泡提示" },
                { "BalloonTooltipText", "悬浮说明" },
                { "Visibility", "可见" },
                { "Sensitivity", "可用" },
                { "Group", "成组显示" },
                { "Expanded", "默认展开" },
                { "HideGroup", "隐藏分组框" },
                { "Focus", "默认焦点" },
                { "CanFocus", "可获得焦点" },
                { "Many", "选择模式（单选/多选）" },
                { "StepStatus", "步骤状态" },
                { "AutoCommit", "自动提交" },
                { "Icon", "图标" },
                { "Bitmap", "位图" },
                { "Column", "所在列" },
                { "Value", "默认值" },
                { "MinimumValue", "最小值" },
                { "MaximumValue", "最大值" },
                { "Increment", "步长" },
                { "DockPolicy", "尺寸策略" },
                { "NavigationStyle", "按钮布局" },
                { "Automation Language", "生成语言" },
                { "Generate Comment", "生成注释" },
                { "Generate Partial Classes", "生成 partial 类" },
                { "Update", "Update 回调" },
                { "OK", "OK 回调" },
                { "Apply", "Apply 回调" },
                { "Cancel", "Cancel 回调" },
                { "Close", "Close 回调" },
                { "Initialize", "Initialize 回调" },
                { "Dialog Shown", "DialogShown 回调" },
                { "Filter", "Filter 回调" },
                { "Journal", "日志" },
                { "Block Name", "块名（目录）" },
                { "Block Icon", "块图标（目录）" },
                { "Catalog Tooltip", "目录说明" },
                { "Catalog Category", "目录分类" },
                { "KeyboardFocus", "键盘焦点" },
                { "CanKeyboardFocus", "可获键盘焦点" },
                { "CommandSnapToggleMask", "命令吸附开关掩码" },
                { "Generate Block Specific Code", "生成块专有代码" },
                { "EPCallback", "入口回调（EPCallback）" },
                { "EPMenu", "入口菜单（EPMenu）" },
                { "EPUserEntry", "用户入口（EPUserEntry）" },
                { "Focus Notify", "焦点通知" },
                { "Keyboard Focus Notify", "键盘焦点通知" },
                { "Enable OK/Apply Button", "由代码控制按钮可用" },
                { "Selection", "选择设置" },
                { "Owner", "所属" },
                { "Attachments", "附着" },
            };

        private static string PropertyLabel(DlxProperty p)
        {
            string name;
            return PropertyNames.TryGetValue(p.Id, out name) ? name : p.Id;
        }

        private static string GroupLabel(string group)
        {
            if (string.IsNullOrEmpty(group))
            {
                return "其它";
            }
            string g = group.TrimEnd(':');
            if (g.IndexOf("General", StringComparison.OrdinalIgnoreCase) >= 0) return "常规";
            if (g.IndexOf("Block Specific", StringComparison.OrdinalIgnoreCase) >= 0) return "块专属";
            if (g.IndexOf("Attachments", StringComparison.OrdinalIgnoreCase) >= 0) return "附着关系";
            if (g.IndexOf("Snap", StringComparison.OrdinalIgnoreCase) >= 0) return "捕捉";
            if (g.IndexOf("Dialog Callbacks", StringComparison.OrdinalIgnoreCase) >= 0) return "对话框回调";
            if (g.IndexOf("Entry Points", StringComparison.OrdinalIgnoreCase) >= 0) return "入口点";
            if (g.IndexOf("Catalog", StringComparison.OrdinalIgnoreCase) >= 0) return "目录";
            if (g.IndexOf("Other", StringComparison.OrdinalIgnoreCase) >= 0) return "其它";
            return g;
        }

        private static int GroupOrder(string label)
        {
            switch (label)
            {
                case "常规": return 0;
                case "块专属": return 1;
                case "附着关系": return 2;
                case "捕捉": return 3;
                case "对话框回调": return 4;
                case "入口点": return 5;
                case "目录": return 6;
                default: return 9;
            }
        }

        private FrameworkElement SectionTitle(string text)
        {
            TextBlock block = new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(6, 8, 6, 4)
            };
            block.Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33));
            return block;
        }

        private void SetStatus(string text)
        {
            if (_status != null)
            {
                _status.Text = text;
            }
        }

        // ══════════════════════════════ 键盘 ══════════════════════════════

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.OriginalSource is TextBox)
            {
                if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    Save();
                    e.Handled = true;
                }
                return;
            }
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            switch (e.Key)
            {
                case Key.Delete:
                    DeleteSelected();
                    e.Handled = true;
                    break;
                case Key.F2:
                    if (_selected != null)
                    {
                        BuildProperties();
                    }
                    break;
                case Key.Up:
                    if (ctrl) { MoveSelected(-1); e.Handled = true; }
                    break;
                case Key.Down:
                    if (ctrl) { MoveSelected(1); e.Handled = true; }
                    break;
                case Key.Z:
                    if (ctrl) { Undo(); e.Handled = true; }
                    break;
                case Key.Y:
                    if (ctrl) { Redo(); e.Handled = true; }
                    break;
                case Key.C:
                    if (ctrl) { CopySelected(); e.Handled = true; }
                    break;
                case Key.V:
                    if (ctrl) { PasteIntoSelected(); e.Handled = true; }
                    break;
                case Key.S:
                    if (ctrl) { Save(); e.Handled = true; }
                    break;
            }
        }

        /// <summary>
        /// 全功能体检（--dlxaudit）：把设计器的每条能力真跑一遍，返回逐项结论。
        /// 只读地跑在 UI 线程上，不弹任何对话框。
        /// </summary>
        internal string AutomationAudit()
        {
            StringBuilder sb = new StringBuilder();
            int pass = 0;
            int fail = 0;

            Action<string, Func<string>> step = (name, body) =>
            {
                try
                {
                    string note = body();
                    pass++;
                    sb.AppendLine("[PASS] " + name + (string.IsNullOrEmpty(note) ? "" : "  —  " + note));
                }
                catch (Exception ex)
                {
                    fail++;
                    sb.AppendLine("[FAIL] " + name + "  —  " + ex.Message);
                }
            };

            string tempDir = Path.Combine(Path.GetTempPath(), "FreePressIdeDlxAudit");
            Directory.CreateDirectory(tempDir);

            string groupId = null;
            string textId = null;
            string toggleId = null;

            step("块模板库", () =>
            {
                int n = DlxTemplateCatalog.All.Count;
                if (n < 50)
                {
                    throw new Exception("只载入 " + n + " 个块类型");
                }
                if (_toolbox == null || _toolbox.Items.Count < 50)
                {
                    throw new Exception("工具箱没填上（" + (_toolbox == null ? "null" : _toolbox.Items.Count.ToString()) + " 项）");
                }
                return n + " 个块类型 / 工具箱 " + _toolbox.Items.Count + " 行（含分类）";
            });

            step("新建空对话框", () =>
            {
                NewDocument("Audit");
                if (_doc.Blocks.Count != 0)
                {
                    throw new Exception("新文档不应该是空的？实际 " + _doc.Blocks.Count + " 个块");
                }
                if (_canvasBody.Children.Count < 2)
                {
                    throw new Exception("画布没画出来");
                }
                return "画布 " + _canvasBody.Children.Count + " 段";
            });

            step("工具箱加块（组）", () =>
            {
                AddBlock(DlxTemplateCatalog.Find("UGS::UICOMP_group"), null);
                if (_doc.Blocks.Count != 1)
                {
                    throw new Exception("顶层块数 " + _doc.Blocks.Count);
                }
                if (!_doc.Blocks[0].IsContainer)
                {
                    throw new Exception("组不是容器");
                }
                groupId = _doc.Blocks[0].ApiName;
                return groupId;
            });

            step("往组里加子控件", () =>
            {
                DlxBlock group = _doc.Blocks[0];
                AddBlock(DlxTemplateCatalog.Find("UICOMP_string"), group);
                AddBlock(DlxTemplateCatalog.Find("UICOMP_toggle"), group);
                if (group.Children.Count != 2)
                {
                    throw new Exception("子块数 " + group.Children.Count);
                }
                if (group.Children[0].Parent == null || group.Children[0].Parent.Id != group.Id)
                {
                    throw new Exception("子块的父容器没接上");
                }
                textId = group.Children[0].ApiName;
                toggleId = group.Children[1].ApiName;
                return textId + " / " + toggleId;
            });

            step("改属性（标题）", () =>
            {
                DlxBlock probe = _doc.Find(textId);
                // 不同版本的块把可见文字放在 Label 或 Title 上，两个都认
                string propId = probe != null && probe.Property("Label") != null ? "Label" : "Title";
                if (probe == null || probe.Property(propId) == null)
                {
                    throw new Exception(textId + " 既没有 Label 也没有 Title");
                }
                if (!AutomationSetProperty(textId, propId, "名称"))
                {
                    throw new Exception("写属性失败（" + textId + "." + propId + "）");
                }
                DlxBlock text = _doc.Find(textId);
                if (text == null || text.DisplayLabel != "名称")
                {
                    throw new Exception("属性没生效，当前 = " + (text == null ? "找不到块" : text.DisplayLabel));
                }
                return textId + "." + propId + " = 名称";
            });

            step("改 API 名（含容器槽同步）", () =>
            {
                DlxBlock text = _doc.Find(textId);
                string oldId = textId;
                RenameBlock(text, "nameBox");
                DlxBlock renamed = _doc.Find("nameBox");
                if (renamed == null)
                {
                    throw new Exception("改名后找不到 nameBox");
                }
                System.Xml.Linq.XElement slot = renamed.Item.Parent;
                if (slot == null || (string)slot.Attribute("id") != "nameBox")
                {
                    throw new Exception("容器槽 id 没跟着改，NX 会丢控件");
                }
                if (_doc.Find(oldId) != null)
                {
                    throw new Exception("旧名还在");
                }
                textId = "nameBox";
                return oldId + " → nameBox";
            });

            step("上移 / 下移", () =>
            {
                DlxBlock toggle = _doc.Find(toggleId);
                SelectBlock(toggle, true);
                string before = FirstChild(_doc.Blocks[0]);
                MoveSelected(-1);
                string after = FirstChild(_doc.Blocks[0]);
                if (before == after)
                {
                    throw new Exception("顺序没变：" + before);
                }
                MoveSelected(1);
                string back = FirstChild(_doc.Blocks[0]);
                if (back != before)
                {
                    throw new Exception("下移没回到原位：" + back + " ≠ " + before);
                }
                return before + " → " + after + " → " + back;
            });

            step("撤销 / 重做", () =>
            {
                string current = FirstChild(_doc.Blocks[0]);
                Undo();
                string undone = FirstChild(_doc.Blocks[0]);
                Redo();
                string redone = FirstChild(_doc.Blocks[0]);
                if (undone == current)
                {
                    throw new Exception("撤销无效");
                }
                if (redone != current)
                {
                    throw new Exception("重做没回到原状：" + redone + " ≠ " + current);
                }
                return "撤销→" + undone + "，重做→" + redone;
            });

            step("复制 / 粘贴", () =>
            {
                int before = _doc.AllBlocks.Count();
                SelectBlock(_doc.Find("nameBox"), true);
                CopySelected();
                PasteIntoSelected();
                int after = _doc.AllBlocks.Count();
                if (after != before + 1)
                {
                    throw new Exception("粘贴后块数 " + before + " → " + after);
                }
                return before + " → " + after;
            });

            step("删除（可撤销）", () =>
            {
                int before = _doc.AllBlocks.Count();
                SelectBlock(_selected, true);
                DeleteSelected();
                int after = _doc.AllBlocks.Count();
                if (after != before - 1)
                {
                    throw new Exception("删除后块数 " + before + " → " + after);
                }
                Undo();
                if (_doc.AllBlocks.Count() != before)
                {
                    throw new Exception("撤销删除没恢复");
                }
                return before + " → " + after + " → 撤销回 " + before;
            });

            step("移入容器 / 移出容器", () =>
            {
                DlxBlock toggle = _doc.Find(toggleId);
                SelectBlock(toggle, true);
                if (toggle.Parent != null)
                {
                    Outdent();   // 先回到顶层
                }
                if (_doc.Find(toggleId).Parent != null)
                {
                    throw new Exception("移出失败");
                }
                SelectBlock(_doc.Find(toggleId), true);
                Indent();        // 上一个同级块是组（容器）
                if (_doc.Find(toggleId).Parent == null)
                {
                    throw new Exception("移入失败");
                }
                string parent = _doc.Find(toggleId).Parent.Id;
                Outdent();
                if (_doc.Find(toggleId).Parent != null)
                {
                    throw new Exception("再移出失败");
                }
                return toggleId + " ⇄ " + parent;
            });

            step("校验面板", () =>
            {
                ValidateNow(false);
                List<DlxIssue> issues = DlxValidator.Validate(_doc);
                if (issues.Any(i => i.Level == DlxIssueLevel.Error))
                {
                    throw new Exception("有错误：" + string.Join("; ", issues.Where(i => i.Level == DlxIssueLevel.Error).Select(i => i.Message)));
                }
                if (_issues.Items.Count != issues.Count)
                {
                    throw new Exception("面板条数 " + _issues.Items.Count + " ≠ 实际 " + issues.Count);
                }
                return issues.Count + " 条（无错误）";
            });

            step("树 / 画布 / 属性面板", () =>
            {
                int blocks = _doc.AllBlocks.Count();
                TreeViewItem root = _tree.Items.Count > 0 ? _tree.Items[0] as TreeViewItem : null;
                if (root == null || root.Items.Count != _doc.Blocks.Count)
                {
                    throw new Exception("树没建全");
                }
                if (_canvasBody.Children.Count < 2)
                {
                    throw new Exception("画布段数 " + _canvasBody.Children.Count);
                }
                if (_canvasNavHost == null || _canvasNavHost.Content == null)
                {
                    throw new Exception("按钮条没画出来（NX 对话框底下应该有确定/取消）");
                }
                if (_propsHost.Children.Count == 0)
                {
                    throw new Exception("属性面板是空的");
                }
                return blocks + " 个块 / 树根 " + root.Items.Count + " 支 / 画布 " + _canvasBody.Children.Count + " 段 + 按钮条 / 属性 " + _propsHost.Children.Count + " 组";
            });

            step("保存 / 重新载入", () =>
            {
                string path = Path.Combine(tempDir, "audit.dlx");
                _doc.Save(path);
                int before = _doc.AllBlocks.Count();
                string title = _doc.Title;
                LoadFile(path);
                if (_doc.AllBlocks.Count() != before)
                {
                    throw new Exception("重载后块数 " + _doc.AllBlocks.Count() + " ≠ " + before);
                }
                if (_doc.Title != title)
                {
                    throw new Exception("重载后标题变了：" + _doc.Title);
                }
                return Path.GetFileName(path) + "：" + before + " 个块，标题「" + title + "」";
            });

            step("生成 C# / C++ 代码", () =>
            {
                string cs = DlxCodeGen.GenerateCSharp(_doc);
                string cpp = DlxCodeGen.GenerateCpp(_doc);
                if (!cs.Contains("GetBlock(\"" + groupId + "\")"))
                {
                    throw new Exception("C# 缺少 " + groupId + " 的 GetBlock");
                }
                if (!cs.Contains("nameBox"))
                {
                    throw new Exception("C# 没带上改名后的控件");
                }
                if (!cpp.Contains("ufusr"))
                {
                    throw new Exception("C++ 缺 ufusr");
                }
                return "C# " + cs.Length + " 字符 / C++ " + cpp.Length + " 字符";
            });

            step("真实 .dlx 打开（本机语料）", () =>
            {
                string[] candidates =
                {
                    @"D:\ChaoFan\Application\AddAsmAtt.dlx",
                    @"D:\ChaoFan\Application\addNote.dlx"
                };
                string path = candidates.FirstOrDefault(File.Exists);
                if (string.IsNullOrEmpty(path))
                {
                    return "本机无语料，跳过";
                }
                int before = _doc.AllBlocks.Count();
                LoadFile(path);
                int loaded = _doc.AllBlocks.Count();
                if (loaded == 0)
                {
                    throw new Exception("解析出 0 个块");
                }
                if (_propsHost.Children.Count == 0 && _tree.Items.Count == 0)
                {
                    throw new Exception("界面没刷新");
                }
                return Path.GetFileName(path) + "：" + before + " → " + loaded + " 个块";
            });

            sb.AppendLine();
            sb.AppendLine("DLX DESIGNER AUDIT: " + (fail == 0 ? "ALL PASSED" : fail + " FAILED") +
                          "  (" + pass + " 项通过 / " + fail + " 项失败)");
            return sb.ToString();
        }

        private static string FirstChild(DlxBlock parent)
        {
            return parent.Children.Count > 0 ? parent.Children[0].ApiName : "(空)";
        }

        /// <summary>供自动化回归使用：不弹窗地把当前文档序列化出去。</summary>
        internal string AutomationDump()
        {
            return _doc == null ? string.Empty : _doc.ToXml();
        }

        /// <summary>供自动化回归使用：按 API 名选中块并返回属性摘要。</summary>
        internal string AutomationSelect(string apiName)
        {
            DlxBlock block = _doc != null ? _doc.Find(apiName) : null;
            if (block == null)
            {
                return null;
            }
            SelectBlock(block, true);
            StringBuilder sb = new StringBuilder();
            foreach (DlxProperty p in block.Properties)
            {
                sb.AppendLine(p.Id + "=" + (p.IsEnum && p.SelectedOption != null ? p.SelectedOption.Name : p.RawValue));
            }
            return sb.ToString();
        }

        /// <summary>供自动化回归使用：加一个块并返回它的 API 名。</summary>
        internal string AutomationAddBlock(string className, string parentApiName)
        {
            DlxBlockTemplate t = DlxTemplateCatalog.Find(className);
            if (t == null)
            {
                return null;
            }
            DlxBlock parent = string.IsNullOrEmpty(parentApiName) ? null : _doc.Find(parentApiName);
            AddBlock(t, parent);
            return _selected != null ? _selected.ApiName : null;
        }

        /// <summary>供自动化回归使用：设置属性。</summary>
        internal bool AutomationSetProperty(string apiName, string propertyId, string value)
        {
            DlxBlock b = _doc != null ? _doc.Find(apiName) : null;
            if (b == null)
            {
                return false;
            }
            DlxProperty p = b.Property(propertyId);
            if (p == null)
            {
                return false;
            }
            PushUndo();
            if (p.IsLogical)
            {
                p.BoolValue = string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
            }
            else if (p.IsEnum)
            {
                DlxOption o = p.Options.FirstOrDefault(x =>
                    string.Equals(x.Name, value, StringComparison.OrdinalIgnoreCase) ||
                    x.Value == value);
                if (o == null)
                {
                    return false;
                }
                p.SelectOption(o);
            }
            else
            {
                p.RawValue = value;
            }
            RebuildAll();
            return true;
        }
    }
}


