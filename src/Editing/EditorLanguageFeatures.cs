﻿using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════════
    //  9. Code Action 灯泡菜单 — 参考: src/vs/editor/contrib/codeAction/
    //  VS Code 的 Ctrl+. 快速修复/重构建议菜单：
    //    光标处或选中行有诊断/重构机会时显示灯泡，按 Ctrl+. 弹出修复列表。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>Code Action 数据。对应 VS Code 的 CodeAction。</summary>
#if false // DUPLICATE CodeAction
    public sealed class CodeAction
    {
        public string Title { get; set; }
        public string Kind { get; set; } // "quickfix" | "refactor" | "source"
        public string Command { get; set; }
        public Action Execute { get; set; }
        public bool IsPreferred { get; set; }
        public bool IsAI { get; set; }
        public List<TextEdit> Edits { get; set; }
    }
#endif // CodeAction

    /// <summary>文本编辑操作。对应 VS Code 的 WorkspaceEdit。</summary>
#if false // DUPLICATE TextEdit
    public sealed class TextEdit
    {
        public int StartOffset { get; set; }
        public int EndOffset { get; set; }
        public string NewText { get; set; }
    }
#endif // TextEdit

    /// <summary>Code Action Provider 接口。对应 VS Code 的 CodeActionProvider。</summary>
    public interface ICodeActionProvider
    {
        string LanguageId { get; }
        Task<List<CodeAction>> ProvideCodeActionsAsync(TextDocument document, int offset, CancellationToken token);
    }

    /// <summary>
    /// Code Action 控制器。对应 VS Code 的 CodeActionController。
    /// Ctrl+. 弹出快速修复/重构菜单。
    /// </summary>
    public sealed class CodeActionController
    {
        private readonly TextEditor _editor;
        private readonly Popup _popup;
        private readonly List<CodeAction> _currentActions = new List<CodeAction>();
        private readonly DispatcherTimer _timer;

        public CodeActionController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));

            _popup = new Popup
            {
                Placement = PlacementMode.Bottom,
                PlacementTarget = editor.TextArea,
                StaysOpen = false,
                AllowsTransparency = true
            };

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _timer.Tick += (s, e) => { _timer.Stop(); _ = CheckActions(); };

            editor.Document.TextChanged += (s, e) => _timer.Start();
            editor.TextArea.Caret.PositionChanged += (s, e) => _timer.Start();
        }

        /// <summary>Ctrl+.：手动触发 Code Action 菜单。</summary>
        public void Trigger()
        {
            _ = ShowActionsAsync();
        }

        private async Task CheckActions()
        {
            var actions = await GetActionsAtCaret();
            _currentActions.Clear();
            _currentActions.AddRange(actions);
        }

        private async Task ShowActionsAsync()
        {
            var actions = await GetActionsAtCaret();
            _currentActions.Clear();
            _currentActions.AddRange(actions);

            if (actions.Count == 0)
            {
                // 无操作可用时不弹窗
                return;
            }

            ShowPopup(actions);
        }

        private async Task<List<CodeAction>> GetActionsAtCaret()
        {
            if (_editor?.Document == null) return new List<CodeAction>();

            int offset = _editor.TextArea.Caret.Offset;
            string languageId = _editor is CodeEditor ce ? ce.CodeLanguage?.ToLowerInvariant() : null;

            var result = new List<CodeAction>();

            // 内置：LISP 代码快速修复
            if (languageId == "lisp")
            {
                result.AddRange(GetLispCodeActions(offset));
            }

            // 内置：通用代码修复
            result.AddRange(GetUniversalCodeActions(offset));

            return result;
        }

        /// <summary>LISP 语言的 Code Actions。</summary>
        private List<CodeAction> GetLispCodeActions(int offset)
        {
            var actions = new List<CodeAction>();
            var doc = _editor.Document;
            var line = doc.GetLineByOffset(offset);
            string lineText = doc.GetText(line);

            // 未闭合括号修复
            int openCount = lineText.Count(c => c == '(');
            int closeCount = lineText.Count(c => c == ')');
            if (openCount > closeCount)
            {
                actions.Add(new CodeAction
                {
                    Title = "补全 " + (openCount - closeCount) + " 个闭合括号",
                    Kind = "quickfix",
                    IsPreferred = true,
                    Execute = () =>
                    {
                        int insertOffset = line.Offset + line.Length;
                        doc.Insert(insertOffset, new string(')', openCount - closeCount));
                    }
                });
            }

            // 添加注释
            if (!lineText.TrimStart().StartsWith(";;"))
            {
                actions.Add(new CodeAction
                {
                    Title = "为当前行添加注释",
                    Kind = "refactor",
                    Execute = () =>
                    {
                        doc.Insert(line.Offset, ";; ");
                    }
                });
            }

            // 提取为函数
            var selection = _editor.TextArea.Selection;
            if (!selection.IsEmpty && selection.Length > 10)
            {
                string selectedText = selection.GetText();
                if (selectedText.StartsWith("("))
                {
                    actions.Add(new CodeAction
                    {
                        Title = "提取为新函数...",
                        Kind = "refactor.extract",
                        Execute = () =>
                        {
                            string funcName = "extracted-function";
                            string newFunc = "(defun " + funcName + " ()\n  " + selectedText + "\n)\n\n";
                            var firstLine = doc.GetLineByNumber(1);
                            doc.Insert(firstLine.Offset, newFunc);
                        }
                    });
                }
            }

            return actions;
        }

        /// <summary>通用 Code Actions（适用于所有语言）。</summary>
        private List<CodeAction> GetUniversalCodeActions(int offset)
        {
            var actions = new List<CodeAction>();
            var doc = _editor.Document;
            var line = doc.GetLineByOffset(offset);
            string lineText = doc.GetText(line);

            // 行尾空白清除
            if (lineText != lineText.TrimEnd())
            {
                actions.Add(new CodeAction
                {
                    Title = "移除行尾空白",
                    Kind = "source",
                    IsPreferred = true,
                    Execute = () =>
                    {
                        string trimmed = lineText.TrimEnd();
                        doc.Replace(line.Offset, line.Length, trimmed);
                    }
                });
            }

            // Tab → 空格转换
            if (lineText.Contains("\t"))
            {
                actions.Add(new CodeAction
                {
                    Title = "将 Tab 转换为空格",
                    Kind = "source",
                    Execute = () =>
                    {
                        string replaced = lineText.Replace("\t", "    ");
                        doc.Replace(line.Offset, line.Length, replaced);
                    }
                });
            }

            return actions;
        }

        private void ShowPopup(List<CodeAction> actions)
        {
            var list = new ListBox
            {
                FontSize = 12,
                MinWidth = 200,
                MaxWidth = 400
            };
            IdeTheme.Bind(list, ListBox.BackgroundProperty, IdeTheme.BackgroundKey);
            IdeTheme.Bind(list, ListBox.ForegroundProperty, IdeTheme.ForegroundKey);
            IdeTheme.Bind(list, ListBox.BorderBrushProperty, IdeTheme.BorderKey);

            foreach (var action in actions)
            {
                string prefix = action.Kind == "quickfix" ? "🔧 "
                    : action.Kind == "refactor" ? "♻ "
                    : action.Kind == "refactor.extract" ? "📦 "
                    : "📝 ";
                list.Items.Add(prefix + action.Title);
            }

            list.SelectedIndex = 0;
            list.SelectionChanged += (s, e) =>
            {
                if (list.SelectedIndex >= 0 && list.SelectedIndex < actions.Count)
                {
                    var action = actions[list.SelectedIndex];
                    _popup.IsOpen = false;
                    action.Execute?.Invoke();
                }
            };

            _popup.Child = list;

            // 定位到光标位置
            var caret = _editor.TextArea.Caret;
            var visualPos = _editor.TextArea.TextView.GetVisualPosition(caret.Position, VisualYPosition.LineBottom);
            _popup.PlacementRectangle = new Rect(
                _editor.PointToScreen(visualPos),
                new Size(0, 0));
            _popup.IsOpen = true;

            // 键盘导航
            list.Focus();
            list.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    _popup.IsOpen = false;
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter)
                {
                    e.Handled = true; // SelectionChanged 处理执行
                }
            };
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  10. Inline Completions Ghost Text — 参考: src/vs/editor/contrib/inlineCompletions/
    //  VS Code 的 Ghost Text：在光标后方以灰色半透明文字显示补全建议，
    //  按 Tab 接受。本实现集成 AI 补全和基于文档上下文的补全。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>Ghost Text 数据。对应 VS Code 的 GhostText。</summary>
    public sealed class GhostText
    {
        public int LineNumber { get; set; }
        public int Column { get; set; }
        public string Text { get; set; }
    }

    /// <summary>Inline Completion Provider 接口。</summary>
    public interface IInlineCompletionProvider
    {
        Task<GhostText> ProvideInlineCompletionAsync(TextDocument document, int offset, CancellationToken token);
    }

    /// <summary>
    /// Ghost Text 渲染器和控制器。
    /// 在光标后方以灰色文字显示补全建议，按 Tab 接受。
    /// </summary>
    public sealed class GhostTextController : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        private GhostText _currentGhost;
        private readonly DispatcherTimer _timer;
        private CancellationTokenSource _cts;

        public KnownLayer Layer => KnownLayer.Background;
        
        public GhostTextController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _timer.Tick += (s, e) => { _timer.Stop(); _ = FetchGhostText(); };

            editor.Document.TextChanged += (s, e) => { ClearGhost(); _timer.Start(); };
            editor.TextArea.Caret.PositionChanged += (s, e) => { ClearGhost(); _timer.Start(); };
            editor.TextArea.TextView.BackgroundRenderers.Add(this);

            // Tab 键接受
            editor.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Tab && _currentGhost != null)
                {
                    AcceptGhost();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape && _currentGhost != null)
                {
                    ClearGhost();
                    e.Handled = true;
                }
            };
        }

        private async Task FetchGhostText()
        {
            if (_editor?.Document == null) return;

            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;

            try
            {
                await Task.Delay(50, token); // 防抖
                if (token.IsCancellationRequested) return;

                var ghost = await ProvideGhostText(_editor.Document, _editor.TextArea.Caret.Offset, token);
                if (token.IsCancellationRequested) return;

                _currentGhost = ghost;
                _editor.TextArea.TextView.InvalidateLayer(Layer);
            }
            catch (OperationCanceledException) { }
        }

        private async Task<GhostText> ProvideGhostText(TextDocument doc, int offset, CancellationToken token)
        {
            var caretLine = doc.GetLineByOffset(offset);
            string lineText = doc.GetText(caretLine);
            int column = offset - caretLine.Offset;

            // 基于文档上下文的补全：查找文档中已有的相同前缀行
            string prefix = lineText.Substring(0, column).TrimEnd();
            if (string.IsNullOrEmpty(prefix) || prefix.Length < 3) return null;

            // 搜索文档后续行是否有匹配
            var allText = doc.Text;
            int searchStart = caretLine.Offset + caretLine.TotalLength;
            int maxSearch = Math.Min(searchStart + 5000, allText.Length);

            for (int i = searchStart; i < maxSearch; i++)
            {
                if (allText[i] == '\n' || i == searchStart)
                {
                    int lineStart = i == searchStart ? searchStart : i + 1;
                    int lineEnd = allText.IndexOf('\n', lineStart);
                    if (lineEnd < 0) lineEnd = allText.Length;
                    string candidate = allText.Substring(lineStart, lineEnd - lineStart).TrimEnd();

                    if (candidate.StartsWith(prefix) && candidate.Length > prefix.Length)
                    {
                        string completion = candidate.Substring(column);
                        if (!string.IsNullOrWhiteSpace(completion))
                        {
                            return new GhostText
                            {
                                LineNumber = caretLine.LineNumber,
                                Column = column + 1,
                                Text = completion
                            };
                        }
                    }
                }
            }

            return null;
        }

        private void AcceptGhost()
        {
            if (_currentGhost == null) return;
            var doc = _editor.Document;
            int offset = _editor.TextArea.Caret.Offset;
            doc.Insert(offset, _currentGhost.Text);
            _editor.TextArea.Caret.Offset = offset + _currentGhost.Text.Length;
            ClearGhost();
        }

        private void ClearGhost()
        {
            _currentGhost = null;
            _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (_currentGhost == null || !textView.VisualLinesValid) return;

            try
            {
                var docLine = textView.Document.GetLineByNumber(_currentGhost.LineNumber);
                var visualLine = textView.GetVisualLine(_currentGhost.LineNumber);
                if (visualLine == null) return;

                double xPos = visualLine.GetVisualPosition(
                    visualLine.FirstDocumentLine.Offset + _currentGhost.Column - 1,
                    VisualYPosition.TextTop).X;
                double yPos = visualLine.GetVisualPosition(
                    visualLine.FirstDocumentLine.Offset + _currentGhost.Column - 1,
                    VisualYPosition.TextTop).Y;

                var ghostBrush = new SolidColorBrush(Color.FromArgb(80, 128, 128, 128));

                var formattedText = new FormattedText(
                    _currentGhost.Text,
                    System.Globalization.CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    new Typeface(_editor.FontFamily, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal),
                    _editor.FontSize,
                    ghostBrush,
                    1.0);

                drawingContext.DrawText(formattedText, new Point(xPos, yPos));
            }
            catch { }
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  11. Parameter Hints 参数提示 — 参考: src/vs/editor/contrib/parameterHints/
    //  VS Code 的 Ctrl+Shift+Space：函数调用时显示参数签名提示弹窗，
    //  高亮当前参数位置，支持 Tab 切换重载。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>参数签名。对应 VS Code 的 SignatureHelp。</summary>
#if false // DUPLICATE SignatureInfo
    public sealed class SignatureInfo
    {
        public string Label { get; set; }
        public string Documentation { get; set; }
        public List<ParameterInfo> Parameters { get; set; } = new List<ParameterInfo>();
        public int ActiveParameter { get; set; }
    }
#endif // SignatureInfo

    /// <summary>参数信息。对应 VS Code 的 ParameterInformation。</summary>
#if false // DUPLICATE ParameterInfo
    public sealed class ParameterInfo
    {
        public string Label { get; set; }
        public string Documentation { get; set; }
    }
#endif // ParameterInfo

    /// <summary>
    /// 参数提示控制器。对应 VS Code 的 ParameterHintsController。
    /// Ctrl+Shift+Space 手动触发，输入逗号或括号时自动触发。
    /// </summary>
    public sealed class ParameterHintsController
    {
        private readonly TextEditor _editor;
        private readonly Popup _popup;
        private SignatureInfo _currentSignature;
        private int _currentOverload = 0;
        private List<SignatureInfo> _overloads;

        public ParameterHintsController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));

            _popup = new Popup
            {
                Placement = PlacementMode.Bottom,
                PlacementTarget = editor.TextArea,
                StaysOpen = false,
                AllowsTransparency = true
            };

            editor.TextArea.Caret.PositionChanged += (s, e) => { if (_popup.IsOpen) UpdateHint(); };
            editor.Document.TextChanged += (s, e) => { if (_popup.IsOpen) UpdateHint(); };
            editor.PreviewKeyDown += (s, e) =>
            {
                if (_popup.IsOpen)
                {
                    if (e.Key == Key.Escape) { _popup.IsOpen = false; e.Handled = true; }
                    else if (e.Key == Key.Tab || (e.Key == Key.Down && Keyboard.Modifiers == ModifierKeys.Shift))
                    {
                        CycleOverload(1);
                        e.Handled = true;
                    }
                    else if (e.Key == Key.Up && Keyboard.Modifiers == ModifierKeys.Shift)
                    {
                        CycleOverload(-1);
                        e.Handled = true;
                    }
                }
            };
        }

        /// <summary>Ctrl+Shift+Space：手动触发参数提示。</summary>
        public void Trigger()
        {
            UpdateHint();
            if (_currentSignature != null)
            {
                _popup.IsOpen = true;
            }
        }

        private void UpdateHint()
        {
            if (_editor?.Document == null) return;

            int offset = _editor.TextArea.Caret.Offset;
            var sigs = GetSignatures(offset);
            _overloads = sigs;

            if (sigs.Count == 0)
            {
                _popup.IsOpen = false;
                return;
            }

            if (_currentOverload >= sigs.Count) _currentOverload = 0;
            _currentSignature = sigs[_currentOverload];

            ShowHint();
        }

        /// <summary>获取光标所在函数调用的签名信息。</summary>
        private List<SignatureInfo> GetSignatures(int offset)
        {
            var doc = _editor.Document;
            var result = new List<SignatureInfo>();

            // 向左查找最近的 ( 
            int parenOffset = -1;
            int depth = 0;
            for (int i = offset - 1; i >= 0; i--)
            {
                char c = doc.GetCharAt(i);
                if (c == ')') depth++;
                else if (c == '(')
                {
                    if (depth == 0) { parenOffset = i; break; }
                    depth--;
                }
                else if (c == '\n' && i < offset - 200) break; // 限制搜索范围
            }

            if (parenOffset < 0) return result;

            // 提取函数名
            int nameEnd = parenOffset;
            int nameStart = nameEnd - 1;
            while (nameStart >= 0 && (char.IsLetterOrDigit(doc.GetCharAt(nameStart)) || doc.GetCharAt(nameStart) == '_'))
                nameStart--;
            nameStart++;
            string funcName = doc.GetText(nameStart, nameEnd - nameStart);

            if (string.IsNullOrEmpty(funcName)) return result;

            // 计算当前参数索引（逗号数量）
            int paramIndex = 0;
            depth = 0;
            for (int i = parenOffset + 1; i < offset; i++)
            {
                char c = doc.GetCharAt(i);
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (c == ',' && depth == 0) paramIndex++;
            }

            // LISP 函数签名
            string languageId = _editor is CodeEditor ce ? ce.CodeLanguage?.ToLowerInvariant() : null;
            if (languageId == "lisp")
            {
                var sig = GetLispSignature(funcName, paramIndex);
                if (sig != null) result.Add(sig);
            }

            // 通用：根据文档中已有的 defun/定义生成签名
            if (result.Count == 0)
            {
                var genericSig = GetGenericSignature(doc, funcName, paramIndex);
                if (genericSig != null) result.Add(genericSig);
            }

            return result;
        }

        private SignatureInfo GetLispSignature(string funcName, int paramIndex)
        {
            // 查找 LISP 函数数据库
            var db = FreePress.LispDebugger.Core.LispFunctionDatabase.Instance;
            if (db == null) return null;
            var allFuncs = db.All;
            var match = allFuncs.FirstOrDefault(f => string.Equals(f.Name, funcName, StringComparison.OrdinalIgnoreCase));
            if (match == null) return null;

            // 从 Parameters 字段解析参数名
            var args = new List<string>();
            if (!string.IsNullOrEmpty(match.Parameters))
            {
                var parts = match.Parameters.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var p in parts)
                {
                    var colonIdx = p.IndexOf(':');
                    string argName = colonIdx > 0 ? p.Substring(0, colonIdx).Trim() : p.Trim();
                    if (!string.IsNullOrEmpty(argName)) args.Add(argName);
                }
            }

            var sig = new SignatureInfo
            {
                Label = "(" + funcName + " " + string.Join(" ", args) + ")",
                Documentation = match.DescriptionZh ?? match.Description ?? funcName + " 函数",
                ActiveParameter = Math.Min(paramIndex, args.Count - 1)
            };

            foreach (var arg in args)
            {
                sig.Parameters.Add(new SignatureParameter
                {
                    Label = arg,
                    Documentation = funcName + " 的参数: " + arg
                });
            }

            return sig;
        }

        private SignatureInfo GetGenericSignature(TextDocument doc, string funcName, int paramIndex)
        {
            // 从文档中查找 defun 定义
            var text = doc.Text;
            int defunIdx = text.IndexOf("(defun " + funcName, StringComparison.OrdinalIgnoreCase);
            if (defunIdx < 0) defunIdx = text.IndexOf("(defun  " + funcName, StringComparison.OrdinalIgnoreCase);
            if (defunIdx < 0) return null;

            int lineEnd = text.IndexOf('\n', defunIdx);
            if (lineEnd < 0) lineEnd = text.Length;
            string defunLine = text.Substring(defunIdx, lineEnd - defunIdx);

            int parenStart = defunLine.IndexOf('(', defunIdx >= 0 ? funcName.Length + 7 : 0);
            int parenEnd = defunLine.IndexOf(')', parenStart);
            if (parenStart < 0 || parenEnd < 0) return null;

            string argsStr = defunLine.Substring(parenStart + 1, parenEnd - parenStart - 1);
            var args = argsStr.Split(new[] { ' ', '/' }, StringSplitOptions.RemoveEmptyEntries).ToList();

            var sig = new SignatureInfo
            {
                Label = "(" + funcName + " " + string.Join(" ", args) + ")",
                Documentation = funcName + "（当前文件定义）",
                ActiveParameter = Math.Min(paramIndex, args.Count - 1)
            };

            foreach (var arg in args)
            {
                sig.Parameters.Add(new SignatureParameter { Label = arg });
            }

            return sig;
        }

        private void CycleOverload(int delta)
        {
            if (_overloads == null || _overloads.Count == 0) return;
            _currentOverload = (_currentOverload + delta + _overloads.Count) % _overloads.Count;
            _currentSignature = _overloads[_currentOverload];
            ShowHint();
        }

        private void ShowHint()
        {
            if (_currentSignature == null) return;

            var panel = new StackPanel { Margin = new Thickness(8) };
            IdeTheme.Bind(panel, StackPanel.BackgroundProperty, IdeTheme.BackgroundKey);

            // 签名标签
            var sigLabel = new TextBlock
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 500
            };
            IdeTheme.Fore(sigLabel);

            if (_overloads != null && _overloads.Count > 1)
            {
                sigLabel.Text = "[" + (_currentOverload + 1) + "/" + _overloads.Count + "] " + _currentSignature.Label;
            }
            else
            {
                sigLabel.Text = _currentSignature.Label;
            }

            // 高亮当前参数
            if (_currentSignature.Parameters != null && _currentSignature.Parameters.Count > 0)
            {
                int activeIdx = Math.Min(_currentSignature.ActiveParameter, _currentSignature.Parameters.Count - 1);
                var activeParam = _currentSignature.Parameters[activeIdx];
                if (activeParam != null)
                {
                    sigLabel.Inlines.Add(new Run("\n"));
                    var paramRun = new Run("▼ " + activeParam.Label)
                    {
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Color.FromRgb(255, 200, 0))
                    };
                    sigLabel.Inlines.Add(paramRun);

                    if (!string.IsNullOrEmpty(activeParam.Documentation))
                    {
                        sigLabel.Inlines.Add(new Run("\n" + activeParam.Documentation) { Foreground = new SolidColorBrush(Color.FromArgb(180, 128, 128, 128)) });
                    }
                }
            }

            panel.Children.Add(sigLabel);

            // 文档
            if (!string.IsNullOrEmpty(_currentSignature.Documentation))
            {
                var docLabel = new TextBlock
                {
                    Text = _currentSignature.Documentation,
                    FontSize = 11,
                    Opacity = 0.6,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 500,
                    Margin = new Thickness(0, 4, 0, 0)
                };
                IdeTheme.ForeDim(docLabel);
                panel.Children.Add(docLabel);
            }

            var border = new Border
            {
                Child = panel,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6),
                CornerRadius = new CornerRadius(4)
            };
            IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.BackgroundKey);
            IdeTheme.Bind(border, Border.BorderBrushProperty, IdeTheme.BorderKey);

            _popup.Child = border;

            // 定位到光标
            var caret = _editor.TextArea.Caret;
            var visualPos = _editor.TextArea.TextView.GetVisualPosition(caret.Position, VisualYPosition.LineBottom);
            _popup.PlacementRectangle = new Rect(
                _editor.PointToScreen(visualPos),
                new Size(0, 0));
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  12. Context Key 系统 — 参考: src/vs/platform/contextkey/common/contextkey.ts
    //  VS Code 的 when 表达式引擎：用于控制命令/菜单/快捷键的可见性和启用状态。
    //  支持：editorLangId == 'lisp', editorHasSelection, !editorReadonly, &&, ||
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 上下文键表达式。对应 VS Code 的 ContextKeyExpr。
    /// 支持：defined(key), !key, key == value, key != value, &&, ||
    /// </summary>
    public abstract class ContextKeyExpr
    {
        public abstract bool Evaluate(IContextKeyContext context);
        public abstract string Serialize();

        public static ContextKeyExpr Equals(string key, string value)
            => new ComparisonExpr(key, "==", value);
        public static ContextKeyExpr NotEquals(string key, string value)
            => new ComparisonExpr(key, "!=", value);
        public static ContextKeyExpr Defined(string key)
            => new DefinedExpr(key);
        public static ContextKeyExpr Not(string key)
            => new NotExpr(key);
        public static ContextKeyExpr And(params ContextKeyExpr[] exprs)
            => new AndExpr(exprs);
        public static ContextKeyExpr Or(params ContextKeyExpr[] exprs)
            => new OrExpr(exprs);
        public static ContextKeyExpr True => new TrueExpr();
        public static ContextKeyExpr False => new FalseExpr();

        /// <summary>解析 when 表达式字符串。</summary>
        public static ContextKeyExpr Parse(string expr)
        {
            if (string.IsNullOrWhiteSpace(expr)) return True;
            return ContextKeyExprParser.Parse(expr);
        }

        private sealed class TrueExpr : ContextKeyExpr
        {
            public override bool Evaluate(IContextKeyContext context) => true;
            public override string Serialize() => "true";
        }

        private sealed class FalseExpr : ContextKeyExpr
        {
            public override bool Evaluate(IContextKeyContext context) => false;
            public override string Serialize() => "false";
        }

        private sealed class DefinedExpr : ContextKeyExpr
        {
            private readonly string _key;
            public DefinedExpr(string key) { _key = key; }
            public override bool Evaluate(IContextKeyContext context) => context.HasValue(_key);
            public override string Serialize() => _key;
        }

        private sealed class NotExpr : ContextKeyExpr
        {
            private readonly string _key;
            public NotExpr(string key) { _key = key; }
            public override bool Evaluate(IContextKeyContext context) => !context.HasValue(_key);
            public override string Serialize() => "!" + _key;
        }

        private sealed class ComparisonExpr : ContextKeyExpr
        {
            private readonly string _key, _op, _value;
            public ComparisonExpr(string key, string op, string value) { _key = key; _op = op; _value = value; }
            public override bool Evaluate(IContextKeyContext context)
            {
                string val = context.GetValue(_key);
                if (_op == "==") return string.Equals(val, _value, StringComparison.OrdinalIgnoreCase);
                if (_op == "!=") return !string.Equals(val, _value, StringComparison.OrdinalIgnoreCase);
                if (_op == ">") { return double.TryParse(val, out double d1) && double.TryParse(_value, out double d2) && d1 > d2; }
                if (_op == ">=") { return double.TryParse(val, out double d1) && double.TryParse(_value, out double d2) && d1 >= d2; }
                if (_op == "<") { return double.TryParse(val, out double d1) && double.TryParse(_value, out double d2) && d1 < d2; }
                if (_op == "<=") { return double.TryParse(val, out double d1) && double.TryParse(_value, out double d2) && d1 <= d2; }
                return false;
            }
            public override string Serialize() => _key + " " + _op + " '" + _value + "'";
        }

        private sealed class AndExpr : ContextKeyExpr
        {
            private readonly ContextKeyExpr[] _exprs;
            public AndExpr(ContextKeyExpr[] exprs) { _exprs = exprs; }
            public override bool Evaluate(IContextKeyContext context) => _exprs.All(e => e.Evaluate(context));
            public override string Serialize() => string.Join(" && ", _exprs.Select(e => e.Serialize()));
        }

        private sealed class OrExpr : ContextKeyExpr
        {
            private readonly ContextKeyExpr[] _exprs;
            public OrExpr(ContextKeyExpr[] exprs) { _exprs = exprs; }
            public override bool Evaluate(IContextKeyContext context) => _exprs.Any(e => e.Evaluate(context));
            public override string Serialize() => string.Join(" || ", _exprs.Select(e => "(" + e.Serialize() + ")"));
        }
    }

    /// <summary>上下文键上下文接口。</summary>
    public interface IContextKeyContext
    {
        string GetValue(string key);
        bool HasValue(string key);
        void SetValue(string key, string value);
        void RemoveValue(string key);
    }

    /// <summary>默认上下文键上下文实现。</summary>
    public sealed class ContextKeyContext : IContextKeyContext
    {
        private readonly Dictionary<string, string> _values =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string GetValue(string key)
        {
            _values.TryGetValue(key, out string val);
            return val;
        }

        public bool HasValue(string key) => _values.ContainsKey(key);

        public void SetValue(string key, string value)
        {
            if (value == null) _values.Remove(key);
            else _values[key] = value;
        }

        public void RemoveValue(string key) => _values.Remove(key);
    }

    /// <summary>when 表达式解析器。</summary>
    internal static class ContextKeyExprParser
    {
        public static ContextKeyExpr Parse(string expr)
        {
            expr = expr.Trim();
            if (string.IsNullOrEmpty(expr)) return ContextKeyExpr.True;

            // 处理 ||
            int orIdx = FindTopLevel(expr, "||");
            if (orIdx >= 0)
            {
                var left = Parse(expr.Substring(0, orIdx));
                var right = Parse(expr.Substring(orIdx + 2));
                return ContextKeyExpr.Or(left, right);
            }

            // 处理 &&
            int andIdx = FindTopLevel(expr, "&&");
            if (andIdx >= 0)
            {
                var left = Parse(expr.Substring(0, andIdx));
                var right = Parse(expr.Substring(andIdx + 2));
                return ContextKeyExpr.And(left, right);
            }

            // 处理括号
            if (expr.StartsWith("(") && expr.EndsWith(")"))
                return Parse(expr.Substring(1, expr.Length - 2));

            // 处理 !key
            if (expr.StartsWith("!"))
                return ContextKeyExpr.Not(expr.Substring(1).Trim());

            // 处理比较
            string[] ops = { "==", "!=", ">=", "<=", ">", "<" };
            foreach (var op in ops)
            {
                int idx = expr.IndexOf(op);
                if (idx > 0)
                {
                    string key = expr.Substring(0, idx).Trim();
                    string value = expr.Substring(idx + op.Length).Trim().Trim('\'', '"');
                    if (op == "==") return ContextKeyExpr.Equals(key, value);
                    if (op == "!=") return ContextKeyExpr.NotEquals(key, value);
                    return ContextKeyExpr.Equals(key, value); // 简化
                }
            }

            // defined
            return ContextKeyExpr.Defined(expr);
        }

        private static int FindTopLevel(string expr, string sep)
        {
            int depth = 0;
            for (int i = 0; i < expr.Length - sep.Length + 1; i++)
            {
                char c = expr[i];
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (depth == 0 && i + sep.Length <= expr.Length && expr.Substring(i, sep.Length) == sep)
                    return i;
            }
            return -1;
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  13. Command Service 统一命令服务 — 参考: src/vs/platform/commands/common/commands.ts
    //  VS Code 的 ICommandService：统一命令注册/执行/事件通知，
    //  支持命令执行前/后事件、命令元数据、命令参数约束。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>命令元数据。对应 VS Code 的 ICommandMetadata。</summary>
    public sealed class CommandMetadata
    {
        public string Description { get; set; }
        public string Category { get; set; }
        public string[] Args { get; set; }
    }
}
// Note: CommandService, NotificationService, CallHierarchyWindow,
// LocalHistoryService, and LocalHistoryWindow are implemented in
// AdvancedFeatures2b.cs to avoid file size limits.