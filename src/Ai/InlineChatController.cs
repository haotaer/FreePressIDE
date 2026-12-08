using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Ai
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/contrib/inlineChat/browser/inlineChatController.ts
    //  和 src/vs/workbench/contrib/inlineChat/browser/inlineChatZoneWidget.ts
    //
    //  VS Code 的 InlineChat (Ctrl+I) 是编辑器内的 AI 对话框：
    //    1. 用户按 Ctrl+I → 在光标位置弹出输入框
    //    2. 输入指令 → AI 生成代码编辑建议（diff 预览）
    //    3. 接受 / 拒绝 / 重新生成
    //
    //  本实现用 WPF Popup + TextBox 做轻量级 InlineChat：
    //    · Ctrl+I 触发
    //    · 在编辑器光标位置弹出输入框
    //    · AI 回复后直接插入/替换选中区域
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 编辑器内联 AI 对话。对应 VS Code 的 InlineChatController。
    /// 在编辑器光标位置弹出输入框，用户输入指令后 AI 生成代码。
    /// </summary>
    public sealed class InlineChatController
    {
        private readonly TextEditor _editor;
        private readonly TextArea _textArea;
        private System.Windows.Controls.Primitives.Popup _popup;
        private TextBox _inputBox;
        private TextBlock _statusText;
        private Button _acceptButton;
        private Button _rejectButton;
        private Button _regenerateButton;
        private string _originalText;
        private string _generatedText;
        private CancellationTokenSource _cts;
        private bool _isBusy;

        /// <summary>创建 InlineChat 控制器。</summary>
        public InlineChatController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _textArea = editor.TextArea;
            BuildPopup();
        }

        private void BuildPopup()
        {
            _popup = new System.Windows.Controls.Primitives.Popup
            {
                Placement = System.Windows.Controls.Primitives.PlacementMode.Relative,
                AllowsTransparency = true,
                StaysOpen = true,
                Width = 480
            };

            var border = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8)
            };
            IdeTheme.Bind(border, Border.BorderBrushProperty, IdeTheme.BorderKey);
            IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.BackgroundKey);

            var panel = new StackPanel();

            // 标题
            var header = new TextBlock
            {
                Text = "⚡ AI 内联编辑  (Ctrl+Enter 发送 · Esc 取消)",
                FontSize = 11,
                Opacity = 0.7,
                Margin = new Thickness(0, 0, 0, 4)
            };
            IdeTheme.ForeDim(header);
            panel.Children.Add(header);

            // 输入框
            _inputBox = new TextBox
            {
                FontSize = 13,
                Padding = new Thickness(6, 4, 6, 4),
                MinLines = 2,
                MaxLines = 4,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap
            };
            IdeTheme.Bind(_inputBox, Control.BackgroundProperty, IdeTheme.BackgroundKey);
            IdeTheme.Bind(_inputBox, Control.ForegroundProperty, IdeTheme.ForegroundKey);
            _inputBox.KeyDown += OnInputKeyDown;
            panel.Children.Add(_inputBox);

            // 状态提示
            _statusText = new TextBlock
            {
                FontSize = 11,
                Opacity = 0.6,
                Margin = new Thickness(0, 4, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            IdeTheme.ForeDim(_statusText);
            panel.Children.Add(_statusText);

            // 按钮栏
            var btnPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 4, 0, 0)
            };

            _rejectButton = new Button
            {
                Content = "✕ 拒绝 (Esc)",
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(4, 0, 0, 0),
                FontSize = 11,
                Visibility = Visibility.Collapsed
            };
            _rejectButton.Click += (s, e) => Reject();
            btnPanel.Children.Add(_rejectButton);

            _regenerateButton = new Button
            {
                Content = "↻ 重新生成",
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(4, 0, 0, 0),
                FontSize = 11,
                Visibility = Visibility.Collapsed
            };
            _regenerateButton.Click += (s, e) => Regenerate();
            btnPanel.Children.Add(_regenerateButton);

            _acceptButton = new Button
            {
                Content = "✓ 接受 (Ctrl+Enter)",
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(4, 0, 0, 0),
                FontSize = 11,
                Visibility = Visibility.Collapsed
            };
            _acceptButton.Click += (s, e) => Accept();
            btnPanel.Children.Add(_acceptButton);

            panel.Children.Add(btnPanel);

            border.Child = panel;
            _popup.Child = border;
        }

        /// <summary>显示 InlineChat 输入框。</summary>
        public void Show()
        {
            if (_isBusy) return;

            // 记录当前选区（AI 编辑的范围）
            var selection = _textArea.Selection.SurroundingSegment;
            if (selection != null && selection.Length > 0)
            {
                _originalText = _editor.Document.GetText(selection);
            }
            else
            {
                _originalText = null;
            }

            // 定位 Popup 到光标位置
            var caret = _textArea.Caret;
            var visualPos = _textArea.TextView.GetVisualPosition(
                new TextViewPosition(caret.Line, caret.Column),
                VisualYPosition.LineBottom);
            var screenPos = _textArea.PointToScreen(visualPos);

            _popup.PlacementRectangle = new Rect(screenPos.X, screenPos.Y + 18, 0, 0);
            _popup.IsOpen = true;
            _inputBox.Text = "";
            _inputBox.Focus();

            // 状态隐藏
            _statusText.Visibility = Visibility.Collapsed;
            _acceptButton.Visibility = Visibility.Collapsed;
            _rejectButton.Visibility = Visibility.Collapsed;
            _regenerateButton.Visibility = Visibility.Collapsed;
        }

        /// <summary>隐藏 InlineChat。</summary>
        public void Hide()
        {
            _popup.IsOpen = false;
            if (_cts != null)
            {
                _cts.Cancel();
                _cts = null;
            }
            _isBusy = false;
        }

        private void OnInputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                e.Handled = true;
                Send();
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (_isBusy)
                    Hide();
                else
                    Reject();
            }
        }

        /// <summary>发送指令给 AI。</summary>
        private async void Send()
        {
            string prompt = _inputBox.Text.Trim();
            if (string.IsNullOrEmpty(prompt)) return;

            _isBusy = true;
            _cts = new CancellationTokenSource();
            _inputBox.IsEnabled = false;
            _statusText.Text = "正在思考…";
            _statusText.Visibility = Visibility.Visible;

            // 构建系统提示
            string systemPrompt = "You are a code editor assistant. " +
                "Generate ONLY the code that should replace the selected text. " +
                "Do not add markdown code fences or explanations. " +
                "If there is no selection, generate code to insert at the cursor position.";

            // 如果有选区，把选区内容作为上下文
            string userContent = prompt;
            if (!string.IsNullOrEmpty(_originalText))
            {
                userContent = prompt + "\n\nCurrent code:\n```\n" + _originalText + "\n```\n\nReplace the above with:";
            }

            var history = new List<LanguageModelChatMessage>
            {
                LanguageModelChatMessage.System(systemPrompt),
                LanguageModelChatMessage.User(userContent)
            };

            _generatedText = "";

            try
            {
                var reply = await LanguageModelService.Instance.SendRequestAsync(
                    history,
                    null,
                    new Dictionary<string, object> { ["useTools"] = false, ["systemPrompt"] = systemPrompt },
                    delta => { _generatedText += delta.Text; },
                    _cts.Token).ConfigureAwait(false);

                if (!reply.Ok)
                {
                    _statusText.Text = "错误: " + reply.Error;
                    _statusText.Foreground = Brushes.OrangeRed;
                    _isBusy = false;
                    _inputBox.IsEnabled = true;
                    return;
                }

                // 预览 AI 生成的代码
                _statusText.Text = "AI 已生成代码。接受 / 拒绝 / 重新生成？";
                _statusText.Foreground = Brushes.LightGreen;

                // 将生成的代码应用到编辑器（作为预览）
                ApplyGeneratedText();

                // 显示操作按钮
                _acceptButton.Visibility = Visibility.Visible;
                _rejectButton.Visibility = Visibility.Visible;
                _regenerateButton.Visibility = Visibility.Visible;
            }
            catch (OperationCanceledException)
            {
                _statusText.Text = "已取消";
            }
            catch (Exception ex)
            {
                _statusText.Text = "错误: " + ex.Message;
                _statusText.Foreground = Brushes.OrangeRed;
            }

            _isBusy = false;
            _inputBox.IsEnabled = true;
        }

        /// <summary>将生成的代码应用到编辑器（预览模式）。</summary>
        private void ApplyGeneratedText()
        {
            if (string.IsNullOrEmpty(_generatedText)) return;

            _textArea.Dispatcher.Invoke(() =>
            {
                var selection = _textArea.Selection.SurroundingSegment;
                if (selection != null && selection.Length > 0)
                {
                    // 替换选区
                    _editor.Document.Replace(selection, _generatedText);
                }
                else
                {
                    // 在光标位置插入
                    _editor.Document.Insert(_textArea.Caret.Offset, _generatedText);
                }
            });
        }

        /// <summary>接受 AI 生成的代码。</summary>
        private void Accept()
        {
            Hide();
        }

        /// <summary>拒绝 AI 生成的代码（恢复原始文本）。</summary>
        private void Reject()
        {
            if (_originalText != null)
            {
                // 恢复原始文本
                _textArea.Dispatcher.Invoke(() =>
                {
                    var selection = _textArea.Selection.SurroundingSegment;
                    if (selection != null && selection.Length >= _generatedText?.Length)
                    {
                        _editor.Document.Replace(
                            selection.Offset,
                            _generatedText?.Length ?? 0,
                            _originalText);
                    }
                });
            }
            Hide();
        }

        /// <summary>重新生成。</summary>
        private void Regenerate()
        {
            // 先撤销之前的生成
            Reject();
            // 重新发送
            Show();
            _inputBox.Text = "";
            _inputBox.Focus();
        }
    }
}
