using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Ai
{
    /// <summary>
    /// IDE 内的 AI 助手面板。
    ///
    /// 关键点不是"能聊天"，而是"能动手"：模型通过 <see cref="IdeToolRegistry"/> 里的
    /// ide_* 工具直接读文件、跑语法检查、渲染 DCL、查函数文档，结果再回到对话里。
    /// 也就是说，面板 / MCP / CLI 三条路走的是同一套能力，不会出现"面板里做得到、外面做不到"。
    /// </summary>
    public sealed class AiChatWindow : Window
    {
        private readonly RichTextBox _transcript;
        private readonly TextBox _input;
        private readonly TextBlock _status;
        private readonly CheckBox _withFile;
        private readonly CheckBox _withTools;
        private readonly Button _sendButton;
        private readonly Button _stopButton;
        private readonly List<AiMessage> _history = new List<AiMessage>();
        private readonly string _initialSelection;

        private AiSettings _settings;
        private CancellationTokenSource _cancellation;
        private bool _busy;
        private string _lastCode = string.Empty;

        public AiChatWindow()
            : this(null)
        {
        }

        public AiChatWindow(string seedText)
        {
            _settings = AiSettings.Load();
            _initialSelection = seedText;

            Title = "AI 助手 — 可读写工程 / 检查 AutoLISP / 渲染 DCL";
            Width = 980;
            Height = 780;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---------- 顶部 ----------
            Border toolbar = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 6, 8, 6)
            };
            IdeTheme.Section(toolbar);
            WrapPanel bar = new WrapPanel { Orientation = Orientation.Horizontal };
            _withFile = new CheckBox
            {
                Content = "带上当前文件",
                IsChecked = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0),
                ToolTip = "把当前编辑器里的文件路径与内容（截断 24KB）作为上下文发给模型"
            };
            _withTools = new CheckBox
            {
                Content = "允许调用 IDE 工具",
                IsChecked = _settings.UseTools,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0),
                ToolTip = "模型可以读写文件、跑语法检查、渲染 DCL 等（走 ide_* 工具）"
            };
            bar.Children.Add(_withFile);
            bar.Children.Add(_withTools);
            bar.Children.Add(LinkButton("设置", ShowSettings));
            bar.Children.Add(LinkButton("技能", ShowSkills));
            bar.Children.Add(LinkButton("新会话", ResetConversation));
            bar.Children.Add(LinkButton("复制最后代码", CopyLastCode));
            bar.Children.Add(LinkButton("插入编辑器", InsertLastCode));
            bar.Children.Add(LinkButton("接入说明", ShowIntegrationHelp));
            toolbar.Child = bar;
            Grid.SetRow(toolbar, 0);
            root.Children.Add(toolbar);

            // ---------- 对话 ----------
            _transcript = new RichTextBox
            {
                IsReadOnly = true,
                BorderThickness = new Thickness(0),
                FontSize = 13,
                Padding = new Thickness(12),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0)
            };
            IdeTheme.Back(_transcript);
            Grid.SetRow(_transcript, 1);
            root.Children.Add(_transcript);

            // ---------- 输入 ----------
            Grid inputArea = new Grid { Margin = new Thickness(0) };
            IdeTheme.FillPanel(inputArea);
            inputArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            inputArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            inputArea.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _input = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 76,
                MaxHeight = 200,
                Padding = new Thickness(8, 6, 8, 6),
                BorderThickness = new Thickness(1),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontSize = 13
            };
            IdeTheme.Input(_input);
            _input.PreviewKeyDown += Input_PreviewKeyDown;
            inputArea.Children.Add(_input);

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Vertical,
                // 底部留 6px：否则「停止」按钮的下边框会和状态栏贴死，看起来像被裁掉
                Margin = new Thickness(8, 0, 8, 6),
                VerticalAlignment = VerticalAlignment.Bottom
            };
            _sendButton = new Button
            {
                Content = "发送",
                Width = 92,
                Height = 34,
                Margin = new Thickness(0, 0, 0, 6),
                IsDefault = false
            };
            _sendButton.Click += (s, e) => Send();
            _stopButton = new Button
            {
                Content = "停止",
                Width = 92,
                Height = 26,
                IsEnabled = false
            };
            _stopButton.Click += (s, e) => StopGeneration();
            buttons.Children.Add(_sendButton);
            buttons.Children.Add(_stopButton);
            Grid.SetColumn(buttons, 1);
            inputArea.Children.Add(buttons);
            Grid.SetRow(inputArea, 2);
            root.Children.Add(inputArea);

            // ---------- 状态 ----------
            Border statusBar = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(10, 4, 10, 4)
            };
            IdeTheme.Section(statusBar);
            _status = new TextBlock
            {
                Text = DescribeSettings(),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            IdeTheme.Fore(_status);
            statusBar.Child = _status;
            Grid.SetRow(statusBar, 3);
            root.Children.Add(statusBar);

            Content = root;

            AppendSystem("FreePress AI 助手已就绪。\n"
                + "· 直接提问：会在需要时自动读文件、跑语法检查、渲染 DCL\n"
                + "· Enter 发送，Shift+Enter 换行\n"
                + "· " + DescribeSettings() + "\n"
                + "· 其它接入方式（MCP / LSP / CLI）见「接入说明」");

            if (!string.IsNullOrEmpty(_initialSelection))
            {
                _input.Text = _initialSelection;
            }
            Loaded += (s, e) => _input.Focus();
        }

        private string DescribeSettings()
        {
            if (_settings == null)
            {
                return "未配置 AI 服务";
            }
            return "模型 " + _settings.Model + " @ " + _settings.Endpoint
                + (_settings.IsConfigured ? string.Empty : "（未配置 Key，点「设置」）");
        }

        // ------------------------------------------------------------------
        // 会话
        // ------------------------------------------------------------------

        private void ResetConversation()
        {
            _history.Clear();
            _transcript.Document.Blocks.Clear();
            AppendSystem("已开始新会话。");
        }

        private void Input_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                e.Handled = true;
                Send();
            }
        }

        private async void Send()
        {
            if (_busy)
            {
                return;
            }
            string text = (_input.Text ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                return;
            }
            if (!_settings.IsConfigured)
            {
                ShowSettings();
                if (!_settings.IsConfigured)
                {
                    AppendSystem("还没有可用的 AI 服务配置。填好 endpoint / Key / 模型后再发。");
                    return;
                }
            }

            _input.Clear();
            AppendBlock("你", text, IdeTheme.AccentKey);
            _history.Add(AiMessage.User(text));

            _busy = true;
            _sendButton.IsEnabled = false;
            _stopButton.IsEnabled = true;
            _cancellation = new CancellationTokenSource();
            _status.Text = "请求中…";

            try
            {
                List<AiMessage> pending = new List<AiMessage>();
                pending.Add(AiMessage.System(BuildSystemPrompt()));
                pending.AddRange(_history);

                for (int round = 0; round < 6; round++)
                {
                    Run streamRun = AppendStreamBlock("AI");
                    List<AiMessage> messages = new List<AiMessage>();
                    messages.Add(AiMessage.System(BuildSystemPrompt()));
                    messages.AddRange(_history);

                    AiReply reply = await OpenAiClient.CompleteAsync(_settings, messages,
                        _withTools.IsChecked == true,
                        delta => Dispatcher.BeginInvoke(new Action(() =>
                        {
                            streamRun.Text += delta;
                            _transcript.ScrollToEnd();
                        })),
                        _cancellation.Token);

                    if (!reply.Ok)
                    {
                        streamRun.Text += "\n[出错] " + reply.Error;
                        _status.Text = "出错：" + Trim(reply.Error, 120);
                        break;
                    }

                    if (string.IsNullOrEmpty(streamRun.Text))
                    {
                        streamRun.Text = "（无文本回复）";
                    }
                    _history.Add(AiMessage.Assistant(reply.Content, reply.ToolCalls));

                    if (reply.ToolCalls.Count == 0)
                    {
                        _status.Text = "完成" + (string.IsNullOrEmpty(reply.FinishReason) ? string.Empty : "（" + reply.FinishReason + "）");
                        break;
                    }

                    for (int i = 0; i < reply.ToolCalls.Count; i++)
                    {
                        AiToolCall call = reply.ToolCalls[i];
                        if (_cancellation.IsCancellationRequested)
                        {
                            break;
                        }
                        AppendTool("调用 " + call.Name, call.Arguments);
                        string result;
                        try
                        {
                            using (JsonDocument document = ParseArguments(call.Arguments))
                            {
                                IdeToolResult toolResult = IdeToolRegistry.Invoke(call.Name, document.RootElement);
                                result = (toolResult.IsError ? "[工具报错] " : string.Empty) + toolResult.Text;
                            }
                        }
                        catch (Exception ex)
                        {
                            result = "[工具参数解析失败] " + ex.Message;
                        }
                        AppendToolResult(result);
                        _history.Add(AiMessage.Tool(string.IsNullOrEmpty(call.Id) ? "call_" + i : call.Id, call.Name, result));
                    }
                }
            }
            catch (OperationCanceledException)
            {
                AppendSystem("已停止生成。");
                _status.Text = "已停止";
            }
            catch (Exception ex)
            {
                AppendSystem("请求失败：" + ex.Message);
                _status.Text = "请求失败";
            }
            finally
            {
                _busy = false;
                _sendButton.IsEnabled = true;
                _stopButton.IsEnabled = false;
                _cancellation = null;
                ExtractLastCode();
            }
        }

        private static JsonDocument ParseArguments(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return JsonDocument.Parse("{}");
            }
            try
            {
                return JsonDocument.Parse(json);
            }
            catch
            {
                return JsonDocument.Parse("{}");
            }
        }

        private string BuildSystemPrompt()
        {
            StringBuilder sb = new StringBuilder(_settings.SystemPrompt ?? string.Empty);
            sb.AppendLine();
            sb.AppendLine("当前环境：");
            sb.AppendLine("- 工作区根目录: " + IdeToolRegistry.WorkspaceRoot);
            string active = IdeToolRegistry.GetActiveFile != null ? IdeToolRegistry.GetActiveFile() : null;
            sb.AppendLine("- 活动文件: " + (string.IsNullOrEmpty(active) ? "（无）" : active));

            if (_withFile.IsChecked == true && !string.IsNullOrEmpty(active) && File.Exists(active))
            {
                try
                {
                    string content = File.ReadAllText(active);
                    if (content.Length > 24576)
                    {
                        content = content.Substring(0, 24576) + "\n…（已截断）";
                    }
                    sb.AppendLine();
                    sb.AppendLine("当前文件内容（" + Path.GetFileName(active) + "）：");
                    sb.AppendLine("```");
                    sb.AppendLine(content);
                    sb.AppendLine("```");
                }
                catch
                {
                    // 读不到就不带上下文
                }
            }
            return sb.ToString();
        }

        private void StopGeneration()
        {
            if (_cancellation != null)
            {
                _cancellation.Cancel();
            }
        }

        // ------------------------------------------------------------------
        // 显示
        // ------------------------------------------------------------------

        private void AppendSystem(string text)
        {
            AppendBlock("提示", text, "ThirdlyTextBrush");
        }

        private void AppendBlock(string who, string text, string colorKey)
        {
            Paragraph paragraph = new Paragraph { Margin = new Thickness(0, 6, 0, 6) };
            Run whoRun = new Run(who + "  ") { FontWeight = FontWeights.Bold };
            whoRun.SetResourceReference(TextElement.ForegroundProperty, colorKey);
            paragraph.Inlines.Add(whoRun);
            paragraph.Inlines.Add(new Run(text));
            _transcript.Document.Blocks.Add(paragraph);
            _transcript.ScrollToEnd();
        }

        private Run AppendStreamBlock(string who)
        {
            Paragraph paragraph = new Paragraph { Margin = new Thickness(0, 6, 0, 6) };
            Run whoRun = new Run(who + "  ") { FontWeight = FontWeights.Bold };
            whoRun.SetResourceReference(TextElement.ForegroundProperty, "IdeSuccessBrush");
            paragraph.Inlines.Add(whoRun);
            Run run = new Run(string.Empty);
            paragraph.Inlines.Add(run);
            _transcript.Document.Blocks.Add(paragraph);
            _transcript.ScrollToEnd();
            return run;
        }

        private void AppendTool(string header, string detail)
        {
            Paragraph paragraph = new Paragraph
            {
                Margin = new Thickness(12, 2, 0, 2)
            };
            paragraph.SetResourceReference(TextElement.BackgroundProperty, IdeTheme.SectionKey);
            Run toolRun = new Run("🔧 " + header + " ") { FontWeight = FontWeights.SemiBold };
            toolRun.SetResourceReference(TextElement.ForegroundProperty, IdeTheme.AccentKey);
            paragraph.Inlines.Add(toolRun);
            Run detailRun = new Run(Trim(detail ?? string.Empty, 300))
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5
            };
            detailRun.SetResourceReference(TextElement.ForegroundProperty, "SecondaryTextBrush");
            paragraph.Inlines.Add(detailRun);
            _transcript.Document.Blocks.Add(paragraph);
            _transcript.ScrollToEnd();
        }

        private void AppendToolResult(string text)
        {
            string body = Trim(text ?? string.Empty, 900);
            Paragraph paragraph = new Paragraph
            {
                Margin = new Thickness(24, 0, 0, 6)
            };
            paragraph.SetResourceReference(TextElement.BackgroundProperty, IdeTheme.PanelKey);
            Run resultRun = new Run("→ " + body)
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5
            };
            resultRun.SetResourceReference(TextElement.ForegroundProperty, IdeTheme.ForegroundKey);
            paragraph.Inlines.Add(resultRun);
            _transcript.Document.Blocks.Add(paragraph);
            _transcript.ScrollToEnd();
        }

        private static string Trim(string text, int max)
        {
            return IdeTools.Trim(text, max);
        }

        // ------------------------------------------------------------------
        // 代码块
        // ------------------------------------------------------------------

        private void ExtractLastCode()
        {
            string all = new TextRange(_transcript.Document.ContentStart, _transcript.Document.ContentEnd).Text;
            MatchCollection matches = Regex.Matches(all, "```[a-zA-Z0-9#+._-]*\\r?\\n([\\s\\S]*?)```");
            if (matches.Count > 0)
            {
                _lastCode = matches[matches.Count - 1].Groups[1].Value.TrimEnd();
            }
        }

        private void CopyLastCode()
        {
            ExtractLastCode();
            if (string.IsNullOrEmpty(_lastCode))
            {
                _status.Text = "回复里没有代码块。";
                return;
            }
            try
            {
                Clipboard.SetText(_lastCode);
                _status.Text = "已复制最后一段代码（" + _lastCode.Length + " 字符）。";
            }
            catch (Exception ex)
            {
                _status.Text = "复制失败: " + ex.Message;
            }
        }

        private void InsertLastCode()
        {
            ExtractLastCode();
            if (string.IsNullOrEmpty(_lastCode))
            {
                _status.Text = "回复里没有代码块。";
                return;
            }
            if (IdeToolRegistry.InsertIntoEditor == null)
            {
                CopyLastCode();
                return;
            }
            IdeToolRegistry.InsertIntoEditor(_lastCode);
            _status.Text = "已插入到当前编辑器光标处。";
        }

        // ------------------------------------------------------------------
        // 设置 / 帮助
        // ------------------------------------------------------------------

        private void ShowSettings()
        {
            AiSettingsWindow window = new AiSettingsWindow(_settings);
            window.Owner = this;
            if (window.ShowDialog() == true)
            {
                _settings = window.Settings;
                _settings.Save();
                _withTools.IsChecked = _settings.UseTools;
                _status.Text = DescribeSettings();
            }
        }

        /// <summary>
        /// 技能选择器：选中后把技能渲染好的提示词填进输入框，用户再补一句具体要求就能发。
        /// 这样"怎么做一件事"就沉淀在 skills 目录里，而不是每次重新口述。
        /// </summary>
        private void ShowSkills()
        {
            IList<Skill> skills = SkillLibrary.All();
            List<Features.PickItem> items = new List<Features.PickItem>();
            foreach (Skill skill in skills)
            {
                items.Add(new Features.PickItem
                {
                    Label = skill.Name,
                    Detail = "[" + skill.Scope + "] " + (skill.Description ?? string.Empty),
                    Preview = skill.Body,
                    Tag = skill
                });
            }
            if (items.Count == 0)
            {
                AppendSystem("还没有技能。把提示词放到 " + (SkillLibrary.ProjectRoot ?? SkillLibrary.UserRoot)
                    + "\\<技能名>\\SKILL.md，或让我用 ide_skill_new 建一个。");
                return;
            }
            Features.ListPickerWindow picker = new Features.ListPickerWindow(
                "技能（选中后填入输入框）", "输入关键词筛选技能", items, true);
            picker.Owner = this;
            if (picker.ShowDialog() != true || picker.Selected == null)
            {
                return;
            }
            Skill selected = picker.Selected.Tag as Skill;
            if (selected == null)
            {
                return;
            }
            string active = IdeToolRegistry.GetActiveFile != null ? IdeToolRegistry.GetActiveFile() : null;
            string selection = IdeToolRegistry.GetSelection != null ? IdeToolRegistry.GetSelection() : null;
            _input.Text = SkillLibrary.Render(selected, string.Empty, active, selection, IdeToolRegistry.WorkspaceRoot)
                + Environment.NewLine + Environment.NewLine + "（在这行补充本次的具体要求）";
            _input.CaretIndex = _input.Text.Length;
            _input.Focus();
        }

        private void ShowIntegrationHelp()
        {
            AiSnippetWindow window = new AiSnippetWindow(
                "MCP / LSP / CLI 接入说明",
                "把下面这段加到支持 MCP 的客户端的配置里（Claude Desktop 的 claude_desktop_config.json、"
                + "Cursor 的 mcp.json 等）。LSP 客户端填 --lsp 即可。",
                McpSnippet(),
                IdeTools.HelpText());
            window.Owner = this;
            window.ShowDialog();
        }

        /// <summary>自测用的界面状态摘要（--aichat 截图时写进日志，便于核对配置与开关是否就位）。</summary>
        public string DumpUiState()
        {
            string key = string.IsNullOrEmpty(_settings.ApiKey) ? "未配置" : "已配置";
            string model = string.IsNullOrEmpty(_settings.Model) ? "默认" : _settings.Model;
            return "model=" + model
                + " apiKey=" + key
                + " endpoint=" + (_settings.Endpoint ?? string.Empty)
                + " withFile=" + (_withFile.IsChecked == true)
                + " withTools=" + (_withTools.IsChecked == true)
                + " status=" + (_status.Text ?? string.Empty)
                + " tools=" + IdeToolRegistry.All.Count
                + " history=" + _history.Count
                + " inputWidth=" + (int)_input.ActualWidth;
        }

        public static string McpSnippet()
        {
            string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.exe");
            return "{\n"
                + "  \"mcpServers\": {\n"
                + "    \"freepress\": {\n"
                + "      \"command\": \"" + exe.Replace("\\", "\\\\") + "\",\n"
                + "      \"args\": [\"--mcp\", \"--cwd\", \"" + IdeToolRegistry.WorkspaceRoot.Replace("\\", "\\\\") + "\"]\n"
                + "    }\n"
                + "  }\n"
                + "}";
        }

        private static Button LinkButton(string text, Action action)
        {
            Button button = new Button
            {
                Content = text,
                Padding = new Thickness(10, 2, 10, 2),
                Margin = new Thickness(0, 0, 4, 0),
                MinHeight = 24
            };
            IdeTheme.Section(button);
            IdeTheme.Outline(button);
            button.Click += (s, e) => action();
            return button;
        }
    }

    /// <summary>AI 设置对话框：endpoint / key / model / 温度 / 系统提示词。</summary>
    public sealed class AiSettingsWindow : Window
    {
        private readonly TextBox _endpoint;
        private readonly PasswordBox _key;
        private readonly TextBox _model;
        private readonly TextBox _temperature;
        private readonly TextBox _systemPrompt;
        private readonly CheckBox _useTools;
        private readonly TextBlock _hint;

        public AiSettings Settings { get; private set; }

        public AiSettingsWindow(AiSettings settings)
        {
            Settings = settings ?? new AiSettings();
            Title = "AI 设置 — OpenAI 兼容接口（也支持 Ollama / DeepSeek 等）";
            Width = 640;
            Height = 520;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            Grid root = new Grid { Margin = new Thickness(14) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 8; i++)
            {
                root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            AddLabel(root, 0, "Endpoint");
            _endpoint = AddBox(root, 0, Settings.Endpoint,
                "例如 https://api.openai.com/v1 或 http://localhost:11434/v1");

            AddLabel(root, 1, "API Key");
            _key = new PasswordBox
            {
                Password = Settings.ApiKey ?? string.Empty,
                Margin = new Thickness(0, 4, 0, 4),
                Height = 26,
                Padding = new Thickness(4, 2, 4, 2)
            };
            Grid.SetRow(_key, 1);
            Grid.SetColumn(_key, 1);
            root.Children.Add(_key);

            AddLabel(root, 2, "模型");
            _model = AddBox(root, 2, Settings.Model, "gpt-4o-mini / deepseek-chat / qwen2.5-coder …");

            AddLabel(root, 3, "温度");
            _temperature = AddBox(root, 3, Settings.Temperature.ToString("0.##"), "0 ~ 2，代码任务建议 0.1~0.3");

            Grid.SetRow(new TextBlock { Text = string.Empty }, 4);

            AddLabel(root, 5, "系统提示");
            _systemPrompt = new TextBox
            {
                Text = Settings.SystemPrompt,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 180,
                Margin = new Thickness(0, 4, 0, 4),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12
            };
            Grid.SetRow(_systemPrompt, 5);
            Grid.SetColumn(_systemPrompt, 1);
            root.Children.Add(_systemPrompt);

            _useTools = new CheckBox
            {
                Content = "允许模型调用 IDE 工具（ide_read_file / ide_lisp_check / ide_dcl_render …）",
                IsChecked = Settings.UseTools,
                Margin = new Thickness(0, 6, 0, 0)
            };
            Grid.SetRow(_useTools, 6);
            Grid.SetColumnSpan(_useTools, 2);
            root.Children.Add(_useTools);

            _hint = new TextBlock
            {
                Text = "配置保存到 " + AiSettings.ConfigPath + "（明文，仅本机使用）。也可以用环境变量 FREEPRESS_AI_KEY。",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11,
                Margin = new Thickness(0, 8, 0, 0)
            };
            IdeTheme.ForeDim(_hint);
            Grid.SetRow(_hint, 7);
            Grid.SetColumnSpan(_hint, 2);
            root.Children.Add(_hint);

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            Button test = MakeButton("测试连接", TestConnection);
            Button ok = MakeButton("保存", () =>
            {
                Apply();
                DialogResult = true;
            });
            ok.IsDefault = true;
            Button cancel = MakeButton("取消", () => { DialogResult = false; });
            cancel.IsCancel = true;
            buttons.Children.Add(test);
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);

            Grid container = new Grid();
            container.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            container.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            container.Children.Add(root);
            Grid.SetRow(buttons, 1);
            container.Children.Add(buttons);
            Content = container;
        }

        private static void AddLabel(Grid root, int row, string text)
        {
            TextBlock label = new TextBlock
            {
                Text = text,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 6, 8, 0)
            };
            IdeTheme.Fore(label);
            Grid.SetRow(label, row);
            Grid.SetColumn(label, 0);
            root.Children.Add(label);
        }

        private static TextBox AddBox(Grid root, int row, string value, string tooltip)
        {
            TextBox box = new TextBox
            {
                Text = value ?? string.Empty,
                Margin = new Thickness(0, 4, 0, 4),
                Height = 26,
                Padding = new Thickness(4, 2, 4, 2),
                ToolTip = tooltip
            };
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            root.Children.Add(box);
            return box;
        }

        private static Button MakeButton(string text, Action action)
        {
            Button button = new Button
            {
                Content = text,
                Width = 96,
                Height = 28,
                Margin = new Thickness(8, 0, 0, 0)
            };
            button.Click += (s, e) => action();
            return button;
        }

        private void Apply()
        {
            Settings.Endpoint = _endpoint.Text.Trim();
            Settings.ApiKey = _key.Password;
            Settings.Model = _model.Text.Trim();
            double temperature;
            if (double.TryParse(_temperature.Text.Trim(), out temperature))
            {
                Settings.Temperature = Math.Max(0, Math.Min(2, temperature));
            }
            Settings.SystemPrompt = _systemPrompt.Text;
            Settings.UseTools = _useTools.IsChecked == true;
        }

        private async void TestConnection()
        {
            Apply();
            _hint.Text = "测试中…";
            AiReply reply = await OpenAiClient.CompleteAsync(Settings,
                new List<AiMessage> { AiMessage.User("回复 OK 两个字母即可") },
                false, null, CancellationToken.None);
            _hint.Text = reply.Ok
                ? "✓ 连通正常：" + Trim(reply.Content, 60)
                : "✗ " + Trim(reply.Error, 240);
        }

        private static string Trim(string text, int max)
        {
            return IdeTools.Trim(text, max);
        }
    }

    /// <summary>带「复制」的说明窗口（MCP 配置片段 / 帮助文档）。</summary>
    public sealed class AiSnippetWindow : Window
    {
        public AiSnippetWindow(string title, string message, string snippet, string extra)
        {
            Title = title;
            Width = 900;
            Height = 620;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            Grid root = new Grid { Margin = new Thickness(14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock intro = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            IdeTheme.Fore(intro);
            root.Children.Add(intro);

            TextBox snippetBox = new TextBox
            {
                Text = snippet,
                IsReadOnly = true,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                Height = 96,
                TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid.SetRow(snippetBox, 1);
            root.Children.Add(snippetBox);

            TextBox extraBox = new TextBox
            {
                Text = extra,
                IsReadOnly = true,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            Grid.SetRow(extraBox, 2);
            root.Children.Add(extraBox);

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            Button copy = new Button { Content = "复制配置片段", Width = 130, Height = 28, Margin = new Thickness(0, 0, 8, 0) };
            copy.Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetText(snippet);
                    copy.Content = "已复制";
                }
                catch
                {
                    copy.Content = "复制失败";
                }
            };
            Button close = new Button { Content = "关闭", Width = 90, Height = 28, IsCancel = true };
            close.Click += (s, e) => Close();
            buttons.Children.Add(copy);
            buttons.Children.Add(close);
            Grid.SetRow(buttons, 3);
            root.Children.Add(buttons);

            Content = root;
        }
    }
}
