using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace FreePressIde.Editing
{
    // ── FindReplaceState ──────────────────────────────────────────────
    // 对应 VS Code: editor/contrib/find/browser/findState.ts

    public sealed class FindReplaceState
    {
        public string SearchString { get; set; } = string.Empty;
        public string ReplaceString { get; set; } = string.Empty;
        public bool IsRevealed { get; set; }
        public bool IsReplaceRevealed { get; set; }
        public bool IsRegex { get; set; }
        public bool WholeWord { get; set; }
        public bool MatchCase { get; set; }
        public bool PreserveCase { get; set; }
        public bool Loop { get; set; } = true;
        public int MatchesPosition { get; set; }
        public int MatchesCount { get; set; }
        public bool IsSearching { get; set; }
        public event Action StateChanged;

        public void Change(string search = null, string replace = null,
            bool? isRegex = null, bool? wholeWord = null, bool? matchCase = null,
            bool? preserveCase = null, bool? isRevealed = null, bool? isReplaceRevealed = null,
            bool? loop = null)
        {
            if (search != null) SearchString = search;
            if (replace != null) ReplaceString = replace;
            if (isRegex.HasValue) IsRegex = isRegex.Value;
            if (wholeWord.HasValue) WholeWord = wholeWord.Value;
            if (matchCase.HasValue) MatchCase = matchCase.Value;
            if (preserveCase.HasValue) PreserveCase = preserveCase.Value;
            if (isRevealed.HasValue) IsRevealed = isRevealed.Value;
            if (isReplaceRevealed.HasValue) IsReplaceRevealed = isReplaceRevealed.Value;
            if (loop.HasValue) Loop = loop.Value;
            StateChanged?.Invoke();
        }

        public void ChangeMatchInfo(int position, int count)
        {
            MatchesPosition = count == 0 ? 0 : Math.Min(position, count);
            MatchesCount = count;
            StateChanged?.Invoke();
        }

        public bool CanNavigateBack() => Loop || MatchesPosition != 1;
        public bool CanNavigateForward() => Loop || MatchesPosition < MatchesCount;
    }

    // ── FindModel ─────────────────────────────────────────────────────
    // 对应 VS Code: editor/contrib/find/browser/findModel.ts

    public sealed class FindModel
    {
        private readonly TextEditor _editor;
        private readonly FindReplaceState _state;
        private List<(int Offset, int Length)> _matches = new List<(int, int)>();
        private int _currentMatchIndex = -1;
        private const int MatchesLimit = 1999;

        public IReadOnlyList<(int Offset, int Length)> Matches => _matches;
        public FindReplaceState State => _state;

        public FindModel(TextEditor editor, FindReplaceState state)
        {
            _editor = editor;
            _state = state;
            _state.StateChanged += () => RecalculateMatches();
        }

        public void RecalculateMatches()
        {
            _matches.Clear();
            _currentMatchIndex = -1;
            var text = _editor.Document.Text;
            var pattern = _state.SearchString;
            if (string.IsNullOrEmpty(pattern))
            {
                _state.ChangeMatchInfo(0, 0);
                return;
            }

            try
            {
                if (_state.IsRegex)
                {
                    var flags = _state.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase;
                    foreach (Match m in Regex.Matches(text, pattern, flags))
                    {
                        _matches.Add((m.Index, m.Length));
                        if (_matches.Count >= MatchesLimit) break;
                    }
                }
                else
                {
                    var comparison = _state.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                    int idx = 0;
                    while (idx < text.Length)
                    {
                        int pos = text.IndexOf(pattern, idx, comparison);
                        if (pos < 0) break;
                        if (_state.WholeWord)
                        {
                            bool leftOk = pos == 0 || !char.IsLetterOrDigit(text[pos - 1]);
                            bool rightOk = pos + pattern.Length >= text.Length || !char.IsLetterOrDigit(text[pos + pattern.Length]);
                            if (leftOk && rightOk)
                                _matches.Add((pos, pattern.Length));
                        }
                        else
                        {
                            _matches.Add((pos, pattern.Length));
                        }
                        idx = pos + 1;
                        if (_matches.Count >= MatchesLimit) break;
                    }
                }
            }
            catch { /* invalid regex */ }

            _state.ChangeMatchInfo(0, _matches.Count);
        }

        public int FindNext()
        {
            if (_matches.Count == 0) return -1;
            _currentMatchIndex = (_currentMatchIndex + 1) % _matches.Count;
            SelectMatch(_currentMatchIndex);
            _state.ChangeMatchInfo(_currentMatchIndex + 1, _matches.Count);
            return _currentMatchIndex;
        }

        public int FindPrevious()
        {
            if (_matches.Count == 0) return -1;
            _currentMatchIndex = _currentMatchIndex <= 0 ? _matches.Count - 1 : _currentMatchIndex - 1;
            SelectMatch(_currentMatchIndex);
            _state.ChangeMatchInfo(_currentMatchIndex + 1, _matches.Count);
            return _currentMatchIndex;
        }

        private void SelectMatch(int index)
        {
            if (index < 0 || index >= _matches.Count) return;
            var (offset, length) = _matches[index];
            var line = _editor.Document.GetLineByOffset(offset);
            _editor.Select(offset, length);
            _editor.ScrollToLine(line.LineNumber);
        }

        public void ReplaceCurrent()
        {
            if (_currentMatchIndex < 0 || _currentMatchIndex >= _matches.Count) return;
            var (offset, length) = _matches[_currentMatchIndex];
            _editor.Document.Replace(offset, length, _state.ReplaceString);
            RecalculateMatches();
            FindNext();
        }

        public void ReplaceAll()
        {
            if (_matches.Count == 0) return;
            _editor.Document.BeginUpdate();
            // replace from end to start so offsets stay valid
            for (int i = _matches.Count - 1; i >= 0; i--)
            {
                var (offset, length) = _matches[i];
                _editor.Document.Replace(offset, length, _state.ReplaceString);
            }
            _editor.Document.EndUpdate();
            RecalculateMatches();
        }
    }

    // ── FindWidget UI ─────────────────────────────────────────────────
    // 对应 VS Code: editor/contrib/find/browser/findWidget.ts

    public sealed class FindWidget : Border
    {
        private readonly TextEditor _editor;
        private readonly FindReplaceState _state;
        private readonly FindModel _model;
        private TextBox _searchBox;
        private TextBox _replaceBox;
        private TextBlock _resultLabel;
        private Button _prevBtn, _nextBtn, _replaceBtn, _replaceAllBtn;
        private ToggleButton _caseBtn, _wordBtn, _regexBtn, _preserveBtn;
        private Button _closeBtn;
        private bool _isReplacing = false;

        public FindWidget(TextEditor editor)
        {
            _editor = editor;
            _state = new FindReplaceState();
            _model = new FindModel(editor, _state);
            _state.StateChanged += OnStateChanged;
            BuildUi();
            UpdateVisibility();
        }

        private void BuildUi()
        {
            Background = new SolidColorBrush(Color.FromRgb(37, 37, 38));
            BorderBrush = new SolidColorBrush(Color.FromRgb(60, 60, 60));
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(4);
            Padding = new Thickness(6);
            HorizontalAlignment = HorizontalAlignment.Right;
            VerticalAlignment = VerticalAlignment.Top;
            Margin = new Thickness(0, 4, 12, 0);
            Visibility = Visibility.Collapsed;

            var mainPanel = new StackPanel { Orientation = Orientation.Vertical };

            // ── Search row ──
            var searchRow = new DockPanel { LastChildFill = true };

            _closeBtn = new Button
            {
                Content = "x",
                Width = 22,
                Height = 22,
                Margin = new Thickness(2, 0, 4, 0),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                Foreground = Brushes.LightGray,
                ToolTip = "Close (Escape)"
            };
            _closeBtn.Click += (s, e) => Hide();
            DockPanel.SetDock(_closeBtn, Dock.Left);

            _searchBox = new TextBox
            {
                Width = 220,
                Margin = new Thickness(0, 0, 4, 0),
                Background = new SolidColorBrush(Color.FromRgb(60, 60, 60)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(90, 90, 90)),
                Padding = new Thickness(4, 2, 4, 2)
            };
            _searchBox.TextChanged += (s, e) =>
            {
                _state.Change(search: _searchBox.Text);
                _model.RecalculateMatches();
                UpdateResultLabel();
            };
            _searchBox.KeyDown += OnSearchKeyDown;

            _resultLabel = new TextBlock
            {
                Foreground = Brushes.Gray,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 4, 0),
                MinWidth = 50
            };

            var optsPanel = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(optsPanel, Dock.Right);

            _caseBtn = CreateToggle("Aa", "Match Case");
            _caseBtn.Click += (s, e) => _state.Change(matchCase: _caseBtn.IsChecked == true);

            _wordBtn = CreateToggle("\\b", "Match Whole Word");
            _wordBtn.Click += (s, e) => _state.Change(wholeWord: _wordBtn.IsChecked == true);

            _regexBtn = CreateToggle(".*", "Use Regex");
            _regexBtn.Click += (s, e) => _state.Change(isRegex: _regexBtn.IsChecked == true);

            optsPanel.Children.Add(_caseBtn);
            optsPanel.Children.Add(_wordBtn);
            optsPanel.Children.Add(_regexBtn);

            searchRow.Children.Add(_closeBtn);
            searchRow.Children.Add(optsPanel);
            searchRow.Children.Add(_resultLabel);
            searchRow.Children.Add(_searchBox);
            mainPanel.Children.Add(searchRow);

            // ── Replace row ──
            _replaceBox = new TextBox
            {
                Width = 220,
                Margin = new Thickness(24, 2, 4, 0),
                Background = new SolidColorBrush(Color.FromRgb(60, 60, 60)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(90, 90, 90)),
                Padding = new Thickness(4, 2, 4, 2),
                Visibility = Visibility.Collapsed
            };
            _replaceBox.TextChanged += (s, e) => _state.Change(replace: _replaceBox.Text);
            mainPanel.Children.Add(_replaceBox);

            // ── Button row ──
            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 2, 0, 0) };

            _prevBtn = CreateBtn("↑", "Previous Match (Shift+F3)");
            _prevBtn.Click += (s, e) => _model.FindPrevious();

            _nextBtn = CreateBtn("↓", "Next Match (F3)");
            _nextBtn.Click += (s, e) => _model.FindNext();

            _preserveBtn = CreateToggle("AB", "Preserve Case");
            _preserveBtn.Click += (s, e) => _state.Change(preserveCase: _preserveBtn.IsChecked == true);
            _preserveBtn.Visibility = Visibility.Collapsed;

            _replaceBtn = CreateBtn("Replace", "Replace Current");
            _replaceBtn.Click += (s, e) => _model.ReplaceCurrent();
            _replaceBtn.Visibility = Visibility.Collapsed;

            _replaceAllBtn = CreateBtn("All", "Replace All");
            _replaceAllBtn.Click += (s, e) => _model.ReplaceAll();
            _replaceAllBtn.Visibility = Visibility.Collapsed;

            btnRow.Children.Add(_prevBtn);
            btnRow.Children.Add(_nextBtn);
            btnRow.Children.Add(_preserveBtn);
            btnRow.Children.Add(_replaceBtn);
            btnRow.Children.Add(_replaceAllBtn);
            mainPanel.Children.Add(btnRow);

            Child = mainPanel;
        }

        private ToggleButton CreateToggle(string text, string tooltip)
        {
            return new ToggleButton
            {
                Content = text,
                Width = 28,
                Height = 22,
                Margin = new Thickness(1),
                Background = new SolidColorBrush(Color.FromRgb(60, 60, 60)),
                Foreground = Brushes.LightGray,
                BorderBrush = new SolidColorBrush(Color.FromRgb(90, 90, 90)),
                ToolTip = tooltip
            };
        }

        private Button CreateBtn(string text, string tooltip)
        {
            return new Button
            {
                Content = text,
                Height = 22,
                MinWidth = 28,
                Margin = new Thickness(1),
                Background = new SolidColorBrush(Color.FromRgb(60, 60, 60)),
                Foreground = Brushes.LightGray,
                BorderBrush = new SolidColorBrush(Color.FromRgb(90, 90, 90)),
                ToolTip = tooltip
            };
        }

        private void OnSearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                if (Keyboard.Modifiers == ModifierKeys.Shift)
                    _model.FindPrevious();
                else
                    _model.FindNext();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                Hide();
                e.Handled = true;
            }
            else if (e.Key == Key.F3)
            {
                if (Keyboard.Modifiers == ModifierKeys.Shift)
                    _model.FindPrevious();
                else
                    _model.FindNext();
                e.Handled = true;
            }
        }

        private void OnStateChanged()
        {
            UpdateVisibility();
            UpdateResultLabel();
        }

        private void UpdateResultLabel()
        {
            if (_state.MatchesCount == 0)
                _resultLabel.Text = string.IsNullOrEmpty(_state.SearchString) ? "" : "No results";
            else
                _resultLabel.Text = $"{_state.MatchesPosition} of {_state.MatchesCount}";
        }

        private void UpdateVisibility()
        {
            if (_state.IsRevealed)
            {
                Visibility = Visibility.Visible;
                _replaceBox.Visibility = _state.IsReplaceRevealed ? Visibility.Visible : Visibility.Collapsed;
                _replaceBtn.Visibility = _state.IsReplaceRevealed ? Visibility.Visible : Visibility.Collapsed;
                _replaceAllBtn.Visibility = _state.IsReplaceRevealed ? Visibility.Visible : Visibility.Collapsed;
                _preserveBtn.Visibility = _state.IsReplaceRevealed ? Visibility.Visible : Visibility.Collapsed;
                Dispatcher.BeginInvoke(new Action(() => _searchBox.Focus()));
            }
            else
            {
                Visibility = Visibility.Collapsed;
                _editor.TextArea.Focus();
            }
        }

        public void Show(bool withReplace = false)
        {
            _state.Change(isRevealed: true, isReplaceRevealed: withReplace);
            var sel = _editor.SelectedText;
            if (!string.IsNullOrEmpty(sel) && sel.IndexOf('\n') < 0)
            {
                _searchBox.Text = sel;
                _state.Change(search: sel);
                _model.RecalculateMatches();
            }
            UpdateResultLabel();
        }

        public void Hide()
        {
            _state.Change(isRevealed: false);
        }

        public void ToggleReplace()
        {
            _state.Change(isReplaceRevealed: !_state.IsReplaceRevealed);
        }
    }

    // ── FindReplaceController ─────────────────────────────────────────
    // 对应 VS Code: editor/contrib/find/browser/findController.ts

    public sealed class FindReplaceController
    {
        private readonly TextEditor _editor;
        private FindWidget _widget;
        private FindReplaceState _state;

        public FindWidget Widget => _widget;
        public FindReplaceState State => _state;

        public FindReplaceController(TextEditor editor)
        {
            _editor = editor;
            _state = new FindReplaceState();
        }

        public void Attach(DependencyObject container)
        {
            _widget = new FindWidget(_editor);
            // container should be a Panel that can host the widget
            if (container is Panel panel)
            {
                panel.Children.Add(_widget);
            }
            else if (container is ContentControl cc)
            {
                // wrap in a grid overlay
            }
        }

        public void StartFind()
        {
            _widget?.Show(false);
        }

        public void StartReplace()
        {
            _widget?.Show(true);
        }

        public void FindNext()
        {
            _widget?.Visibility.GetType(); // ensure widget exists
            // Use AvalonEdit's built-in search
            var search = _editor as TextEditor;
            // delegate to FindModel if available
        }

        public void CloseFind()
        {
            _widget?.Hide();
        }
    }
}
