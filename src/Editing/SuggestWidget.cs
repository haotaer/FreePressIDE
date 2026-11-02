using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace FreePressIde.Editing
{
    // ── Suggest Model ─────────────────────────────────────────────────
    // 对应 VS Code: editor/contrib/suggest/browser/completionModel.ts

    public sealed class SuggestItem
    {
        public string Label { get; set; }
        public string Detail { get; set; }
        public string Documentation { get; set; }
        public string InsertText { get; set; }
        public string FilterText { get; set; }
        public string SortText { get; set; }
        public CompletionKind Kind { get; set; }
        public int Score { get; set; }
        public bool Preselect { get; set; }
    }

    public enum CompletionKind
    {
        Text, Method, Function, Field, Variable, Class,
        Interface, Module, Property, Unit, Value, Enum,
        Keyword, Snippet, Color, File, Reference, Folder,
        EnumMember, Constant, Struct, Event, Operator, TypeParameter
    }

    public sealed class CompletionModel
    {
        private readonly List<SuggestItem> _items = new List<SuggestItem>();
        private string _filterText = string.Empty;
        private int _selected = 0;

        public ReadOnlyCollection<SuggestItem> Items => _items.AsReadOnly();
        public int SelectedIndex
        {
            get => _selected;
            set => _selected = Math.Max(0, Math.Min(value, _items.Count - 1));
        }
        public SuggestItem SelectedItem => _selected >= 0 && _selected < _items.Count ? _items[_selected] : null;
        public string FilterText
        {
            get => _filterText;
            set { _filterText = value ?? string.Empty; Recalculate(); }
        }

        public void SetItems(IEnumerable<SuggestItem> items)
        {
            _items.Clear();
            _items.AddRange(items.OrderBy(i => i.SortText ?? i.Label));
            _selected = 0;
            Recalculate();
        }

        private void Recalculate()
        {
            if (string.IsNullOrEmpty(_filterText)) return;
            // Score by prefix match
            foreach (var item in _items)
            {
                var text = item.FilterText ?? item.Label;
                if (text.StartsWith(_filterText, StringComparison.OrdinalIgnoreCase))
                    item.Score = 1000 - text.Length;
                else if (text.Contains(_filterText, StringComparison.OrdinalIgnoreCase))
                    item.Score = 500;
                else
                    item.Score = 0;
            }
            _items.Sort((a, b) => b.Score.CompareTo(a.Score));
            _selected = 0;
        }

        public bool HasItems => _items.Count > 0;
        public int Count => _items.Count;
    }

    // ── Suggest Widget ────────────────────────────────────────────────
    // 对应 VS Code: editor/contrib/suggest/browser/suggestWidget.ts

    public sealed class SuggestWidget : Border
    {
        private readonly TextEditor _editor;
        private readonly CompletionModel _model;
        private ListBox _listBox;
        private TextBlock _detailBlock;
        private Border _statusBar;
        private TextBlock _statusText;
        private bool _isVisible;

        public CompletionModel Model => _model;
        public event Action<SuggestItem> ItemSelected;

        public SuggestWidget(TextEditor editor)
        {
            _editor = editor;
            _model = new CompletionModel();
            BuildUi();
            Visibility = Visibility.Collapsed;
        }

        private void BuildUi()
        {
            Background = new SolidColorBrush(Color.FromRgb(37, 37, 38));
            BorderBrush = new SolidColorBrush(Color.FromRgb(60, 60, 60));
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(4);
            MaxWidth = 400;
            MaxHeight = 250;

            var panel = new StackPanel { Orientation = Orientation.Vertical };

            _listBox = new ListBox
            {
                Background = new SolidColorBrush(Color.FromRgb(37, 37, 38)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                MaxHeight = 180
            };
            _listBox.SelectionChanged += OnSelectionChanged;
            _listBox.MouseDoubleClick += OnItemDoubleClick;
            panel.Children.Add(_listBox);

            _detailBlock = new TextBlock
            {
                Foreground = Brushes.LightGray,
                Padding = new Thickness(6, 4, 6, 4),
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 60,
                Background = new SolidColorBrush(Color.FromRgb(30, 30, 30))
            };
            panel.Children.Add(_detailBlock);

            _statusBar = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(45, 45, 45)),
                Child = (_statusText = new TextBlock
                {
                    Foreground = Brushes.Gray,
                    Padding = new Thickness(6, 2, 6, 2),
                    FontSize = 11
                })
            };
            panel.Children.Add(_statusBar);

            Child = panel;
        }

        public void Show(IEnumerable<SuggestItem> items, string filterText)
        {
            _model.SetItems(items);
            _model.FilterText = filterText;
            RenderItems();
            _isVisible = true;
            Visibility = Visibility.Visible;
            UpdateStatus();
        }

        public void Hide()
        {
            _isVisible = false;
            Visibility = Visibility.Collapsed;
        }

        public bool IsVisible => _isVisible;

        public void Filter(string text)
        {
            _model.FilterText = text;
            RenderItems();
            UpdateStatus();
        }

        public void SelectNext()
        {
            if (_model.SelectedIndex < _model.Count - 1)
            {
                _model.SelectedIndex++;
                _listBox.SelectedIndex = _model.SelectedIndex;
            }
        }

        public void SelectPrevious()
        {
            if (_model.SelectedIndex > 0)
            {
                _model.SelectedIndex--;
                _listBox.SelectedIndex = _model.SelectedIndex;
            }
        }

        public void SelectPageDown()
        {
            _model.SelectedIndex = Math.Min(_model.SelectedIndex + 8, _model.Count - 1);
            _listBox.SelectedIndex = _model.SelectedIndex;
        }

        public void SelectPageUp()
        {
            _model.SelectedIndex = Math.Max(_model.SelectedIndex - 8, 0);
            _listBox.SelectedIndex = _model.SelectedIndex;
        }

        public void Confirm()
        {
            if (_model.SelectedItem != null)
            {
                ItemSelected?.Invoke(_model.SelectedItem);
                Hide();
            }
        }

        private void RenderItems()
        {
            _listBox.Items.Clear();
            foreach (var item in _model.Items)
            {
                var stack = new StackPanel { Orientation = Orientation.Horizontal };
                var icon = new TextBlock
                {
                    Text = GetKindIcon(item.Kind),
                    Foreground = GetKindColor(item.Kind),
                    Width = 20,
                    FontWeight = FontWeights.Bold
                };
                var label = new TextBlock
                {
                    Text = item.Label,
                    Foreground = Brushes.White,
                    FontWeight = FontWeights.Normal
                };
                stack.Children.Add(icon);
                stack.Children.Add(label);

                if (!string.IsNullOrEmpty(item.Detail))
                {
                    var detail = new TextBlock
                    {
                        Text = " " + item.Detail,
                        Foreground = Brushes.Gray,
                        FontSize = 11
                    };
                    stack.Children.Add(detail);
                }

                _listBox.Items.Add(stack);
            }
            if (_listBox.Items.Count > 0)
                _listBox.SelectedIndex = 0;
        }

        private string GetKindIcon(CompletionKind kind) => kind switch
        {
            CompletionKind.Method => "M",
            CompletionKind.Function => "F",
            CompletionKind.Field => "F",
            CompletionKind.Variable => "V",
            CompletionKind.Class => "C",
            CompletionKind.Interface => "I",
            CompletionKind.Module => "M",
            CompletionKind.Property => "P",
            CompletionKind.Enum => "E",
            CompletionKind.Keyword => "K",
            CompletionKind.Snippet => "S",
            CompletionKind.Constant => "C",
            CompletionKind.Struct => "S",
            CompletionKind.Event => "E",
            _ => "T"
        };

        private Brush GetKindColor(CompletionKind kind) => kind switch
        {
            CompletionKind.Method or CompletionKind.Function => new SolidColorBrush(Color.FromRgb(220, 220, 170)),
            CompletionKind.Class => new SolidColorBrush(Color.FromRgb(78, 201, 176)),
            CompletionKind.Interface => new SolidColorBrush(Color.FromRgb(78, 201, 176)),
            CompletionKind.Variable or CompletionKind.Field => new SolidColorBrush(Color.FromRgb(156, 220, 254)),
            CompletionKind.Keyword => new SolidColorBrush(Color.FromRgb(86, 156, 214)),
            CompletionKind.Snippet => new SolidColorBrush(Color.FromRgb(255, 198, 109)),
            CompletionKind.Enum or CompletionKind.EnumMember => new SolidColorBrush(Color.FromRgb(184, 215, 163)),
            _ => Brushes.LightGray
        };

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _model.SelectedIndex = _listBox.SelectedIndex;
            var item = _model.SelectedItem;
            if (item != null)
            {
                _detailBlock.Text = item.Documentation ?? item.Detail ?? "";
            }
        }

        private void OnItemDoubleClick(object sender, MouseButtonEventArgs e)
        {
            Confirm();
        }

        private void UpdateStatus()
        {
            _statusText.Text = _model.Count > 0 ? $"{_model.SelectedIndex + 1}/{_model.Count}" : "No suggestions";
        }
    }

    // ── SuggestController ──────────────────────────────────────────────
    // 对应 VS Code: editor/contrib/suggest/browser/suggestController.ts

    public sealed class SuggestController
    {
        private readonly TextEditor _editor;
        private SuggestWidget _widget;
        private readonly DispatcherTimer _timer;
        private Func<string, int, IEnumerable<SuggestItem>> _provider;

        public SuggestWidget Widget => _widget;
        public event Action<SuggestItem> ItemSelected;

        public SuggestController(TextEditor editor)
        {
            _editor = editor;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _timer.Tick += OnTimerTick;
        }

        public void SetProvider(Func<string, int, IEnumerable<SuggestItem>> provider)
        {
            _provider = provider;
        }

        public void Attach(Panel container)
        {
            _widget = new SuggestWidget(_editor);
            _widget.ItemSelected += OnItemSelected;
            container.Children.Add(_widget);
        }

        private void OnItemSelected(SuggestItem item)
        {
            var text = item.InsertText ?? item.Label;
            // Replace the current word with the insertion text
            var doc = _editor.Document;
            var caret = _editor.CaretOffset;
            // Find word start
            int wordStart = caret;
            while (wordStart > 0 && (char.IsLetterOrDigit(doc.GetCharAt(wordStart - 1)) || doc.GetCharAt(wordStart - 1) == '_'))
                wordStart--;
            doc.Replace(wordStart, caret - wordStart, text);
            ItemSelected?.Invoke(item);
        }

        public void Trigger()
        {
            _timer.Stop();
            _timer.Start();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            _timer.Stop();
            if (_provider == null || _widget == null) return;
            var caret = _editor.CaretOffset;
            // Find current word
            var doc = _editor.Document;
            int wordStart = caret;
            while (wordStart > 0 && (char.IsLetterOrDigit(doc.GetCharAt(wordStart - 1)) || doc.GetCharAt(wordStart - 1) == '_'))
                wordStart--;
            var word = doc.GetText(wordStart, caret - wordStart);
            if (word.Length < 1) { _widget.Hide(); return; }

            var items = _provider(word, caret);
            if (items != null && items.Any())
            {
                _widget.Show(items, word);
                PositionWidget();
            }
            else
            {
                _widget.Hide();
            }
        }

        private void PositionWidget()
        {
            if (_widget == null) return;
            // Position below the caret line
            var line = _editor.Document.GetLineByOffset(_editor.CaretOffset);
            var pos = _editor.TextArea.Caret.Position;
            var visualPos = _editor.TextArea.TextView.GetVisualPosition(pos, VisualYPosition.LineBottom);
            _widget.Margin = new Thickness(visualPos.X + 20, visualPos.Y, 0, 0);
        }

        public bool HandleKey(Key key)
        {
            if (_widget == null || !_widget.IsVisible) return false;
            switch (key)
            {
                case Key.Down:
                    _widget.SelectNext();
                    return true;
                case Key.Up:
                    _widget.SelectPrevious();
                    return true;
                case Key.PageDown:
                    _widget.SelectPageDown();
                    return true;
                case Key.PageUp:
                    _widget.SelectPageUp();
                    return true;
                case Key.Tab:
                case Key.Enter:
                    _widget.Confirm();
                    return true;
                case Key.Escape:
                    _widget.Hide();
                    return true;
            }
            return false;
        }
    }
}
