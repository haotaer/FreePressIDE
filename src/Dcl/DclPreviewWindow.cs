using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using FreePressIde.Themes;

namespace FreePressIde.Dcl
{
    /// <summary>
    /// DCL 预览窗口。
    ///
    /// 目标是"在 IDE 里就能看到对话框长什么样"：不需要启动 AutoCAD、不需要 load_dialog。
    /// 交互模式下控件是真的能点的，输入的值会进 <see cref="Values"/>，
    /// 点按钮会把 key 打到日志里 —— 等价于 action_tile 收到的东西。
    /// </summary>
    public sealed class DclPreviewWindow : Window
    {
        private readonly DclDocument _document;
        private readonly ComboBox _dialogPicker;
        private readonly ComboBox _zoomBox;
        private readonly CheckBox _interactive;
        private readonly Border _dialogHost;
        private readonly TextBox _log;
        private readonly ListBox _values;
        private readonly TextBlock _status;

        private DclRenderOptions _options;
        private DclTile _current;
        private string _sourcePath;

        public Dictionary<string, string> Values
        {
            get { return _options != null ? _options.Values : new Dictionary<string, string>(); }
        }

        public DclPreviewWindow(string source, string filePath)
            : this(ParseOrThrow(source), filePath)
        {
        }

        public DclPreviewWindow(DclDocument document, string filePath)
        {
            _document = document ?? new DclDocument();
            _sourcePath = filePath;

            Title = "DCL 预览 — " + (string.IsNullOrEmpty(filePath) ? "未命名" : System.IO.Path.GetFileName(filePath))
                + "（无需 AutoCAD，控件可交互）";
            Width = 900;
            Height = 700;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            Grid outer = new Grid();
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(160), MinHeight = 90 });
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---------- 工具栏 ----------
            Border toolbar = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 6, 8, 6)
            };
            IdeTheme.Section(toolbar);
            WrapPanel bar = new WrapPanel { Orientation = Orientation.Horizontal };

            bar.Children.Add(new TextBlock
            {
                Text = "对话框：",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            });
            _dialogPicker = new ComboBox { Width = 220, Margin = new Thickness(0, 0, 10, 0), MinHeight = 26 };
            _dialogPicker.SelectionChanged += (s, e) => SelectDialog(_dialogPicker.SelectedItem as DclTile);
            bar.Children.Add(_dialogPicker);

            bar.Children.Add(new TextBlock
            {
                Text = "缩放：",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            });
            _zoomBox = new ComboBox { Width = 90, Margin = new Thickness(0, 0, 10, 0), MinHeight = 26 };
            _zoomBox.Items.Add("75%");
            _zoomBox.Items.Add("100%");
            _zoomBox.Items.Add("125%");
            _zoomBox.Items.Add("150%");
            _zoomBox.Items.Add("200%");
            _zoomBox.SelectedIndex = 1;
            _zoomBox.SelectionChanged += (s, e) => RenderDialog();
            bar.Children.Add(_zoomBox);

            _interactive = new CheckBox
            {
                Content = "可交互",
                IsChecked = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            _interactive.Click += (s, e) => RenderDialog();
            bar.Children.Add(_interactive);

            bar.Children.Add(ToolButton("重新渲染", RenderDialog));
            bar.Children.Add(ToolButton("读取当前值", () => { RefreshValues(); AppendLog("当前值：" + DescribeValues()); }));
            bar.Children.Add(ToolButton("复制 DCL", CopySource));
            bar.Children.Add(ToolButton("导出 PNG...", ExportPng));
            bar.Children.Add(ToolButton("在设计器中编辑", OpenDesigner));
            bar.Children.Add(ToolButton("模态运行（桥接）", RunModalViaBridge));
            bar.Children.Add(ToolButton("打开 .dcl 文件...", OpenFile));
            toolbar.Child = bar;
            Grid.SetRow(toolbar, 0);
            outer.Children.Add(toolbar);

            // ---------- 画布 ----------
            _dialogHost = new Border
            {
                Background = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(24),
                Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = 0.18 }
            };
            ScrollViewer scroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _dialogHost
            };
            // 画布外的底色跟主题走；_dialogHost 本身保持白色 —— 它模拟的就是 AutoCAD 的对话框
            IdeTheme.Bind(scroll, Control.BackgroundProperty, IdeTheme.BackgroundKey);
            // 居中需要一层可伸缩的容器，ScrollViewer 直接放 Border 会靠左上
            scroll.HorizontalContentAlignment = HorizontalAlignment.Center;
            Grid.SetRow(scroll, 1);
            outer.Children.Add(scroll);

            // ---------- 底部：事件日志 + 取值 ----------
            Grid bottom = new Grid();
            IdeTheme.FillPanel(bottom);
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });

            DockPanel logPanel = new DockPanel();
            logPanel.Children.Add(new TextBlock
            {
                Text = "交互日志（等价于 action_tile 收到的 key）",
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(8, 4, 8, 4)
            });
            var logHeader = (TextBlock)logPanel.Children[0];
            IdeTheme.Section(logHeader);
            DockPanel.SetDock(logPanel.Children[0], Dock.Top);
            _log = new TextBox
            {
                IsReadOnly = true,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                BorderThickness = new Thickness(0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                TextWrapping = TextWrapping.NoWrap
            };
            logPanel.Children.Add(_log);
            bottom.Children.Add(logPanel);

            var logSplitter = new GridSplitter
            {
                Width = 5,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            IdeTheme.Bind(logSplitter, Control.BackgroundProperty, IdeTheme.BorderKey);
            bottom.Children.Add(logSplitter);
            Grid.SetColumn(bottom.Children[bottom.Children.Count - 1], 1);

            DockPanel valuePanel = new DockPanel();
            IdeTheme.FillPanel(valuePanel);
            TextBlock valueHeader = new TextBlock
            {
                Text = "控件取值（set_tile / get_tile）",
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(8, 4, 8, 4)
            };
            IdeTheme.Section(valueHeader);
            DockPanel.SetDock(valueHeader, Dock.Top);
            valuePanel.Children.Add(valueHeader);
            _values = new ListBox { BorderThickness = new Thickness(0), FontFamily = new FontFamily("Consolas"), FontSize = 12 };
            valuePanel.Children.Add(_values);
            Grid.SetColumn(valuePanel, 2);
            bottom.Children.Add(valuePanel);

            Grid.SetRow(bottom, 2);
            outer.Children.Add(bottom);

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
            Grid.SetRow(statusBar, 3);
            outer.Children.Add(statusBar);

            Content = outer;

            for (int i = 0; i < _document.Dialogs.Count; i++)
            {
                _dialogPicker.Items.Add(_document.Dialogs[i]);
            }
            if (_dialogPicker.Items.Count > 0)
            {
                _dialogPicker.SelectedIndex = 0;
            }
            else
            {
                _status.Text = "这个 DCL 里没有 dialog 定义。";
            }
        }

        private static DclDocument ParseOrThrow(string source)
        {
            DclDocument document;
            string error;
            if (!DclParser.TryParse(source, out document, out error))
            {
                throw new FormatException(error);
            }
            return document;
        }

        /// <summary>从 LISP 提取的多段 DCL 里挑一段打开（解析失败的段会在状态栏提示）。</summary>
        public static DclPreviewWindow FromEmbedded(IList<EmbeddedDcl> embedded, string lispPath)
        {
            if (embedded == null || embedded.Count == 0)
            {
                MessageBox.Show("没有在这个文件里找到 (write-line \"...\") 形式的 DCL。",
                    "DCL 预览", MessageBoxButton.OK, MessageBoxImage.Information);
                return null;
            }
            DclDocument merged = new DclDocument();
            StringBuilder notes = new StringBuilder();
            for (int i = 0; i < embedded.Count; i++)
            {
                DclDocument doc;
                string error;
                if (DclParser.TryParse(embedded[i].Source, out doc, out error))
                {
                    for (int d = 0; d < doc.Dialogs.Count; d++)
                    {
                        if (string.IsNullOrEmpty(doc.Dialogs[d].Name))
                        {
                            doc.Dialogs[d].Name = "extract" + (merged.Dialogs.Count + 1);
                        }
                        merged.Dialogs.Add(doc.Dialogs[d]);
                    }
                }
                else
                {
                    notes.AppendLine("第 " + embedded[i].StartLine + "-" + embedded[i].EndLine + " 行: " + error);
                }
            }
            if (merged.Dialogs.Count == 0)
            {
                MessageBox.Show("提取到的 DCL 无法解析：\n\n" + notes, "DCL 预览",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            DclPreviewWindow window = new DclPreviewWindow(merged, lispPath);
            window.AppendLog("从 " + System.IO.Path.GetFileName(lispPath ?? string.Empty) + " 提取到 "
                + embedded.Count + " 段内嵌 DCL。");
            for (int i = 0; i < embedded.Count; i++)
            {
                window.AppendLog("  · " + embedded[i].Title);
                for (int s = 0; s < embedded[i].DynamicSamples.Count; s++)
                {
                    window.AppendLog("      动态行跳过 → " + embedded[i].DynamicSamples[s]);
                }
            }
            if (notes.Length > 0)
            {
                window.AppendLog("部分段落解析失败：");
                window.AppendLog(notes.ToString());
            }
            return window;
        }

        private void SelectDialog(DclTile dialog)
        {
            _current = dialog;
            if (dialog != null)
            {
                _options = new DclRenderOptions
                {
                    Scale = ZoomScale,
                    Interactive = _interactive.IsChecked == true,
                    Values = DclRenderer.CollectValues(dialog)
                };
                _options.OnEvent = (tile, kind) =>
                {
                    AppendLog("[" + kind + "] :" + tile.Type + "  key=" + (tile.Key ?? "(无)")
                        + (string.IsNullOrEmpty(tile.Label) ? string.Empty : "  label=" + tile.Label));
                    RefreshValues();
                };
            }
            RenderDialog();
            RefreshValues();
        }

        private double ZoomScale
        {
            get
            {
                string text = _zoomBox.SelectedItem as string;
                if (string.IsNullOrEmpty(text))
                {
                    return 1.0;
                }
                double percent;
                if (double.TryParse(text.TrimEnd('%'), out percent))
                {
                    return percent / 100.0;
                }
                return 1.0;
            }
        }

        private void RenderDialog()
        {
            if (_current == null)
            {
                return;
            }
            bool interactive = _interactive.IsChecked == true;
            Dictionary<string, string> carry = _options != null ? _options.Values : null;
            _options = new DclRenderOptions
            {
                Scale = ZoomScale,
                Interactive = interactive,
                Values = carry ?? DclRenderer.CollectValues(_current)
            };
            _options.OnEvent = (tile, kind) =>
            {
                AppendLog("[" + kind + "] :" + tile.Type + "  key=" + (tile.Key ?? "(无)")
                    + (string.IsNullOrEmpty(tile.Label) ? string.Empty : "  label=" + tile.Label));
                RefreshValues();
            };
            try
            {
                _dialogHost.Child = DclRenderer.Render(_current, _options);
                _status.Text = "已渲染 :" + _current.Type + "（" + _current.Children.Count + " 个子控件）"
                    + (interactive ? " · 交互模式：可以输入和点按钮" : " · 静态模式");
            }
            catch (Exception ex)
            {
                _status.Text = "渲染失败: " + ex.Message;
            }
        }

        public void AppendLog(string message)
        {
            _log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + message + Environment.NewLine);
            _log.ScrollToEnd();
        }

        private void RefreshValues()
        {
            if (_values == null || _options == null)
            {
                return;
            }
            _values.Items.Clear();
            foreach (KeyValuePair<string, string> pair in _options.Values)
            {
                string value = pair.Value ?? string.Empty;
                if (value.Length > 40)
                {
                    value = value.Substring(0, 40) + "…";
                }
                _values.Items.Add(pair.Key + " = " + value);
            }
        }

        private string DescribeValues()
        {
            if (_options == null)
            {
                return string.Empty;
            }
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, string> pair in _options.Values)
            {
                if (sb.Length > 0)
                {
                    sb.Append(", ");
                }
                sb.Append(pair.Key).Append('=').Append(pair.Value);
            }
            return sb.ToString();
        }

        private void CopySource()
        {
            try
            {
                Clipboard.SetText(_document.ToSource());
                _status.Text = "DCL 源码已复制到剪贴板。";
            }
            catch (Exception ex)
            {
                _status.Text = "复制失败: " + ex.Message;
            }
        }

        private void ExportPng()
        {
            if (_current == null)
            {
                return;
            }
            Microsoft.Win32.SaveFileDialog dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "PNG 图片 (*.png)|*.png",
                FileName = (string.IsNullOrEmpty(_current.Name) ? "dialog" : _current.Name) + ".png"
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }
            try
            {
                DclRenderer.ExportPng(_current, dialog.FileName, ZoomScale, false);
                _status.Text = "已导出 " + dialog.FileName;
                AppendLog("导出 PNG: " + dialog.FileName);
            }
            catch (Exception ex)
            {
                _status.Text = "导出失败: " + ex.Message;
            }
        }

        private void OpenDesigner()
        {
            DclDesignerWindow designer = new DclDesignerWindow(_document.ToSource(), _sourcePath);
            designer.Show();
            Close();
        }

        /// <summary>
        /// 用桥接层把当前对话框以模态方式真正跑起来：按钮事件、取值、禁用/隐藏、关闭原因
        /// 都走 OpenDclBridge 这一条真实链路，日志里能看到等价于 action_tile / dcl_ 的调用序列。
        /// </summary>
        private void RunModalViaBridge()
        {
            if (_current == null)
            {
                _status.Text = "没有可运行的对话框";
                return;
            }
            try
            {
                AppendLog("桥接运行开始 :" + _current.Type + "  name=" + (_current.Name ?? "(无)"));
                using (OpenDclBridge bridge = new OpenDclBridge())
                {
                    string reason = bridge.Show(_document, _current.Name,
                        (key, kind) => AppendLog("[bridge:" + kind + "] key=" + (key ?? "(无)")));
                    AppendLog("桥接运行结束，关闭原因=" + reason);
                    _status.Text = "桥接运行结束：" + reason;
                }
            }
            catch (Exception ex)
            {
                _status.Text = "桥接运行失败: " + ex.Message;
                AppendLog("桥接运行失败: " + ex.Message);
            }
        }

        private void OpenFile()
        {
            Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "DCL 文件 (*.dcl)|*.dcl|AutoLISP (*.lsp)|*.lsp;*.lisp|所有文件|*.*"
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }
            try
            {
                if (DclExtractor.LooksLikeLisp(dialog.FileName))
                {
                    DclPreviewWindow window = FromEmbedded(
                        DclExtractor.FromFile(dialog.FileName), dialog.FileName);
                    if (window != null)
                    {
                        window.Show();
                        Close();
                    }
                    return;
                }
                string text = File.ReadAllText(dialog.FileName);
                DclDocument document;
                string error;
                if (!DclParser.TryParse(text, out document, out error))
                {
                    MessageBox.Show("解析失败: " + error, "DCL", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                DclPreviewWindow preview = new DclPreviewWindow(document, dialog.FileName);
                preview.Show();
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开失败: " + ex.Message, "DCL", MessageBoxButton.OK, MessageBoxImage.Error);
            }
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
    }
}
