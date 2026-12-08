using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Ai
{
    /// <summary>
    /// "本机 AI 软件探测与配置"窗口。
    ///
    /// 解决两件事：
    ///   1) 装了 Claude Desktop / Cursor / Windsurf / CodeBuddy / Trae… 的用户，
    ///      一键把 FreePress 的 MCP 服务器写进它们各自的配置文件（自动备份原文件）；
    ///   2) 装了 Ollama / LM Studio / Jan 的用户，探测本地 OpenAI 兼容端口，
    ///      一键把 endpoint + 模型写进 IDE 的 AI 设置 —— 不联网、不花 Key 就能用。
    /// </summary>
    public sealed class AiDiscoveryWindow : Window
    {
        private readonly ListBox _list;
        private readonly TextBox _log;
        private readonly TextBlock _count;
        private List<Row> _rows = new List<Row>();

        /// <summary>列表行：把状态拼成一行文本，避免自定义模板再踩 FontSize 类型坑。</summary>
        private sealed class Row
        {
            public AiAppInfo Info;
            public string Text;
            public override string ToString()
            {
                return Text ?? string.Empty;
            }
        }

        public AiDiscoveryWindow()
        {
            Title = "本机 AI 软件探测与配置";
            Width = 900;
            Height = 620;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            var root = new Grid { Margin = new Thickness(12) };
            IdeTheme.Bind(root, Panel.BackgroundProperty, IdeTheme.BackgroundKey);
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(150) });

            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var title = new TextBlock
            {
                Text = "扫描到的 AI 软件：",
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            IdeTheme.ForeDim(title);
            top.Children.Add(title);
            _count = new TextBlock { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            IdeTheme.Fore(_count);
            top.Children.Add(_count);
            root.Children.Add(top);

            _list = new ListBox { BorderThickness = new Thickness(1), DisplayMemberPath = "Text" };
            IdeTheme.List(_list);
            Style itemStyle = Application.Current != null
                ? Application.Current.TryFindResource("IdeFlatListItem") as Style : null;
            if (itemStyle != null)
            {
                _list.ItemContainerStyle = itemStyle;
            }
            _list.MouseDoubleClick += (s, e) => WriteSelectedMcp();
            root.Children.Add(_list);
            Grid.SetRow(_list, 1);

            var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 8) };
            buttons.Children.Add(MakeButton("重新扫描", Rescan, false));
            buttons.Children.Add(MakeButton("写入 MCP 配置", WriteSelectedMcp, true));
            buttons.Children.Add(MakeButton("全部写入 MCP", WriteAllMcp, false));
            buttons.Children.Add(MakeButton("设为 IDE 的 AI 端点", ApplyEndpoint, false));
            buttons.Children.Add(MakeButton("复制 MCP 片段", CopySnippet, false));
            buttons.Children.Add(MakeButton("打开配置文件", OpenConfig, false));
            root.Children.Add(buttons);
            Grid.SetRow(buttons, 2);

            _log = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                BorderThickness = new Thickness(1),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            IdeTheme.Input(_log);
            root.Children.Add(_log);
            Grid.SetRow(_log, 3);

            Content = root;
            Loaded += (s, e) => Rescan();
        }

        private void Rescan()
        {
            _rows = new List<Row>();
            List<AiAppInfo> apps = AiToolDiscovery.Detect();
            int mcp = 0;
            int local = 0;
            foreach (AiAppInfo app in apps)
            {
                string status;
                if (!string.IsNullOrEmpty(app.ConfigPath))
                {
                    status = app.AlreadyConfigured ? "已写入 MCP" : "可写入 MCP";
                    mcp++;
                }
                else if (!string.IsNullOrEmpty(app.Endpoint))
                {
                    status = "本地服务 " + app.Endpoint;
                    local++;
                }
                else
                {
                    status = "仅探测";
                }
                _rows.Add(new Row
                {
                    Info = app,
                    Text = "[" + status + "]  " + app.Name
                        + (string.IsNullOrEmpty(app.Vendor) ? "" : " · " + app.Vendor)
                        + "  （" + app.Category + "）"
                        + (string.IsNullOrEmpty(app.ExePath) ? "" : "  " + app.ExePath)
                });
            }
            _list.ItemsSource = null;
            _list.ItemsSource = _rows;
            if (_rows.Count > 0)
            {
                _list.SelectedIndex = 0;
            }
            _count.Text = _rows.Count + " 个（可写 MCP " + mcp + "，本地模型服务 " + local + "）";
            Write(_log, "扫描完成：共 " + _rows.Count + " 个。双击条目 = 写入 MCP 配置。");
        }

        private AiAppInfo Selected()
        {
            var row = _list.SelectedItem as Row;
            return row != null ? row.Info : null;
        }

        private void WriteSelectedMcp()
        {
            AiAppInfo app = Selected();
            if (app == null)
            {
                Write(_log, "先选一个条目。");
                return;
            }
            string message;
            bool ok = AiToolDiscovery.WriteMcpConfig(app, out message);
            Write(_log, (ok ? "[成功] " : "[失败] ") + app.Name + " — " + message);
            Rescan();
        }

        private void WriteAllMcp()
        {
            int ok = 0;
            int fail = 0;
            foreach (Row row in _rows.ToList())
            {
                if (string.IsNullOrEmpty(row.Info.ConfigPath))
                {
                    continue;
                }
                string message;
                if (AiToolDiscovery.WriteMcpConfig(row.Info, out message))
                {
                    ok++;
                    Write(_log, "[成功] " + row.Info.Name + " — " + message);
                }
                else
                {
                    fail++;
                    Write(_log, "[失败] " + row.Info.Name + " — " + message);
                }
            }
            Write(_log, "批量写入结束：成功 " + ok + "，失败 " + fail);
            Rescan();
        }

        private void ApplyEndpoint()
        {
            AiAppInfo app = Selected();
            if (app == null)
            {
                Write(_log, "先选一个条目。");
                return;
            }
            if (string.IsNullOrEmpty(app.Endpoint))
            {
                Write(_log, app.Name + " 不是本地模型服务，没法设为端点。");
                return;
            }
            string model;
            string error;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                if (AiToolDiscovery.ProbeOpenAiEndpoint(app.Endpoint, out model, out error))
                {
                    string message;
                    if (AiToolDiscovery.ApplyAsIdeEndpoint(app, model, out message))
                    {
                        Write(_log, "[成功] " + message + "（服务在线）");
                    }
                    else
                    {
                        Write(_log, "[失败] " + message);
                    }
                }
                else
                {
                    Write(_log, "[未连上] " + app.Endpoint + " — " + error
                        + "。先启动 " + app.Name + " 再试；仍然连不上就用「仍写入」按钮。");
                    string message;
                    AiToolDiscovery.ApplyAsIdeEndpoint(app, null, out message);
                    Write(_log, "[已预填] " + message + "（服务启动后即可用）");
                }
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        private void CopySnippet()
        {
            try
            {
                string json = AiToolDiscovery.BuildServerEntry().ToJsonString(
                    new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                Clipboard.SetText("\"" + AiToolDiscovery.ServerName + "\": " + json);
                Write(_log, "已复制 MCP 服务器片段到剪贴板，可粘到任何客户端的 mcpServers 里。");
            }
            catch (Exception ex)
            {
                Write(_log, "复制失败: " + ex.Message);
            }
        }

        private void OpenConfig()
        {
            AiAppInfo app = Selected();
            if (app == null)
            {
                return;
            }
            if (string.IsNullOrEmpty(app.ConfigPath))
            {
                Write(_log, app.Name + " 没有可打开的配置文件。");
                return;
            }
            try
            {
                if (File.Exists(app.ConfigPath))
                {
                    Process.Start("explorer.exe", "/select,\"" + app.ConfigPath + "\"");
                }
                else
                {
                    string dir = Path.GetDirectoryName(app.ConfigPath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                        Process.Start("explorer.exe", "\"" + dir + "\"");
                    }
                    Write(_log, "配置文件还不存在：" + app.ConfigPath);
                }
            }
            catch (Exception ex)
            {
                Write(_log, "打开失败: " + ex.Message);
            }
        }

        private Button MakeButton(string text, Action action, bool primary)
        {
            var button = new Button
            {
                Content = text,
                MinWidth = 108,
                Height = 30,
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 12.5
            };
            if (primary)
            {
                IdeTheme.Bind(button, Control.BackgroundProperty, IdeTheme.AccentKey);
                IdeTheme.Bind(button, Control.ForegroundProperty, IdeTheme.BackgroundKey);
            }
            else
            {
                IdeTheme.Bind(button, Control.BackgroundProperty, IdeTheme.SectionKey);
                IdeTheme.Bind(button, Control.ForegroundProperty, IdeTheme.ForegroundKey);
            }
            button.Click += (s, e) => action();
            return button;
        }

        private void Write(TextBox log, string text)
        {
            if (log == null)
            {
                return;
            }
            log.AppendText((text ?? string.Empty) + Environment.NewLine);
            log.ScrollToEnd();
        }
    }
}
