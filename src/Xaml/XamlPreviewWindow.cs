using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Xaml
{
    /// <summary>
    /// WPF XAML 预览 + HandyControl 支持：
    /// 编辑 XAML → 编译预览（支持 HandyControl 控件，如 hc:Button / hc:PropertyGrid）；
    /// 点击预览中的控件 → 在 hc:PropertyGrid 中实时编辑其属性（MIT 开源控件库集成）。
    /// </summary>
    public sealed class XamlPreviewWindow : Window
    {
        private readonly ICSharpCode.AvalonEdit.TextEditor _xamlEditor;
        private readonly ContentControl _previewHost;
        private readonly TextBox _errorBox;
        private readonly HandyControl.Controls.PropertyGrid _propertyGrid;

        public XamlPreviewWindow(string xamlPath)
        {
            Title = "XAML 预览（支持 HandyControl）- " + (string.IsNullOrEmpty(xamlPath) ? "新 XAML" : System.IO.Path.GetFileName(xamlPath));
            Width = 1200;
            Height = 760;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // ---- 左：XAML 编辑器 + 工具栏 ----
            var leftPanel = new DockPanel();
            var toolbar = new ToolBar();
            var previewBtn = new Button { Content = "▶ 编译预览 (F5)", Padding = new Thickness(10, 3, 10, 3) };
            previewBtn.Click += (s, e) => PreviewXaml();
            toolbar.Items.Add(previewBtn);
            var sampleBtn = new Button { Content = "插入 HandyControl 示例", Padding = new Thickness(8, 3, 8, 3) };
            sampleBtn.Click += (s, e) => InsertSample();
            toolbar.Items.Add(sampleBtn);
            var clearBtn = new Button { Content = "清除错误", Padding = new Thickness(8, 3, 8, 3) };
            clearBtn.Click += (s, e) => _errorBox.Text = string.Empty;
            toolbar.Items.Add(clearBtn);
            DockPanel.SetDock(toolbar, Dock.Top);
            leftPanel.Children.Add(toolbar);

            _xamlEditor = new ICSharpCode.AvalonEdit.TextEditor
            {
                ShowLineNumbers = true,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                FontSize = 13
            };
            _xamlEditor.SyntaxHighlighting = ICSharpCode.AvalonEdit.Highlighting.HighlightingManager.Instance.GetDefinition("XML");
            if (ThemeManager.Instance != null)
            {
                ThemeManager.Instance.TrackEditor(_xamlEditor);
                Closed += (s2, e2) => ThemeManager.Instance.UntrackEditor(_xamlEditor);
            }
            _xamlEditor.Text = SampleXaml();
            leftPanel.Children.Add(_xamlEditor);

            // ---- 右：预览 + 属性网格 ----
            var rightPanel = new DockPanel();

            _previewHost = new ContentControl { Focusable = true };
            _previewHost.PreviewMouseLeftButtonDown += PreviewHost_MouseLeftButtonDown;
            var previewScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            previewScroll.Content = _previewHost;
            previewScroll.Background = Brushes.White;
            DockPanel.SetDock(previewScroll, Dock.Top);

            _propertyGrid = new HandyControl.Controls.PropertyGrid
            {
                SelectedObject = null
            };
            // 属性名改为"中文名(英文名)"格式：SelectedObjectChanged 后遍历视觉树改写标签
            _propertyGrid.SelectedObjectChanged += (s, e) => Dispatcher.BeginInvoke(new Action(RenamePropertyGridLabels));
            var propertyLabel = new TextBlock { Text = "选中控件后在此编辑属性（HandyControl.PropertyGrid）", FontWeight = FontWeights.Bold, Padding = new Thickness(4) };
            DockPanel.SetDock(propertyLabel, Dock.Top);
            DockPanel.SetDock(_propertyGrid, Dock.Bottom);
            _propertyGrid.Height = 220;

            rightPanel.Children.Add(_propertyGrid);
            rightPanel.Children.Add(propertyLabel);
            rightPanel.Children.Add(previewScroll);

            // ---- 错误条 ----
            _errorBox = new TextBox
            {
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brushes.Red,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            DockPanel.SetDock(_errorBox, Dock.Bottom);
            _errorBox.Height = 96;
            leftPanel.Children.Add(_errorBox);
            DockPanel.SetDock(_xamlEditor, Dock.Top);

            root.Children.Add(leftPanel);
            Grid.SetColumn(leftPanel, 0);
            var splitter = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
            IdeTheme.Bind(splitter, Control.BackgroundProperty, IdeTheme.BorderKey);
            root.Children.Add(splitter);
            Grid.SetColumn(root.Children[root.Children.Count - 1], 1);
            root.Children.Add(rightPanel);
            Grid.SetColumn(rightPanel, 2);

            Content = root;
            KeyDown += (s, e) => { if (e.Key == Key.F5) PreviewXaml(); };

            if (!string.IsNullOrEmpty(xamlPath) && System.IO.File.Exists(xamlPath))
            {
                _xamlEditor.Text = System.IO.File.ReadAllText(xamlPath);
                PreviewXaml();
            }
        }

        private static string SampleXaml()
        {
            return
                "<!-- 编辑 XAML，点击“编译预览”查看。支持 HandyControl 控件（hc: 前缀）。 -->\n\n" +
                "<StackPanel xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n" +
                "            xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n" +
                "            xmlns:hc=\"https://handyorg.github.io/handycontrol\"\n" +
                "            Width=\"380\">\n" +
                "    <hc:Button Content=\"HandyControl 按钮\" Margin=\"5\"/>\n" +
                "    <hc:TextBox Text=\"HandyControl 文本框\" Margin=\"5\"/>\n" +
                "    <hc:CheckBox Content=\"复选框\" IsChecked=\"True\" Margin=\"5\"/>\n" +
                "    <Button Content=\"普通 WPF 按钮\" Margin=\"5\"/>\n" +
                "    <hc:ProgressBar Value=\"66\" Margin=\"5\"/>\n" +
                "</StackPanel>";
        }

        private void InsertSample()
        {
            _xamlEditor.Text = SampleXaml();
            PreviewXaml();
        }

        private void PreviewXaml()
        {
            _errorBox.Text = string.Empty;
            string xaml = _xamlEditor.Text;
            if (string.IsNullOrWhiteSpace(xaml))
            {
                _errorBox.Text = "XAML 内容为空。";
                _previewHost.Content = null;
                _propertyGrid.SelectedObject = null;
                return;
            }
            try
            {
                object parsed = XamlReader.Parse(xaml);
                if (parsed is FrameworkElement || parsed is UIElement)
                {
                    _previewHost.Content = parsed;
                    _propertyGrid.SelectedObject = parsed;
                    _errorBox.Text = "✓ 编译预览成功。点击预览中的控件可编辑其属性（含 HandyControl 控件）。";
                }
                else
                {
                    _previewHost.Content = null;
                    _errorBox.Text = "✓ 解析成功，但根对象不是可显示的 UIElement。";
                }
            }
            catch (Exception ex)
            {
                _previewHost.Content = null;
                _propertyGrid.SelectedObject = null;
                _errorBox.Text = "XAML 错误: " + ex.Message;
            }
        }

        private void PreviewHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_previewHost.Content == null)
            {
                return;
            }
            Point pos = e.GetPosition(_previewHost);
            Visual visual = _previewHost.Content as Visual;
            if (visual == null)
            {
                return;
            }
            HitTestResult hit = VisualTreeHelper.HitTest(visual, pos);
            if (hit == null)
            {
                return;
            }
            DependencyObject obj = hit.VisualHit;
            while (obj != null && !(obj is FrameworkElement))
            {
                obj = VisualTreeHelper.GetParent(obj);
            }
            FrameworkElement fe = obj as FrameworkElement;
            if (fe == null)
            {
                return;
            }
            _propertyGrid.SelectedObject = fe;
            _errorBox.Text = "已选中: " + fe.GetType().Name + " — 在下方属性网格编辑属性。";
            fe.Focus();
        }

        /// <summary>PropertyGrid 渲染后遍历视觉树，把属性名改为"中文名(英文名)"格式。</summary>
        private void RenamePropertyGridLabels()
        {
            if (_propertyGrid == null) return;
            _propertyGrid.UpdateLayout();
            RenameLabelsInVisual(_propertyGrid);
        }

        /// <summary>递归遍历视觉树，把 TextBlock 的文本按 WPF 属性中英对照表改写。</summary>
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
                    if (WpfAttrNames.TryFormatCategory(tb.Text, out formatted))
                    {
                        tb.Text = formatted;
                    }
                }
                RenameLabelsInVisual(child);
            }
        }
    }
}
